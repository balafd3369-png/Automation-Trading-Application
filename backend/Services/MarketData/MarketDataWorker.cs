using System.Diagnostics;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using TradeWithBeast.Broker;
using TradeWithBeast.Configuration;
using TradeWithBeast.Services;

namespace TradeWithBeast.Services.MarketData;

/// <summary>
/// Day 4 platform worker — m.Stock WebSocket for Platform live symbols (indices; optional equities via
/// <see cref="ChartOptions.PlatformEquityLiveEnabled"/>), Timescale upsert, Redis preload, ChartHub broadcast.
/// </summary>
public sealed class MarketDataWorker : BackgroundService
{
    private static readonly TimeSpan SubscribeRefresh = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan IdleReconnect = TimeSpan.FromSeconds(45);
    private static readonly TimeSpan DemoTickInterval = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan SlowFrameThreshold = TimeSpan.FromMilliseconds(500);

    private readonly IOptionsMonitor<ChartOptions> _options;
    private readonly MStockAuthClient _auth;
    private readonly PlatformCandlePipeline _pipeline;
    private readonly MStockPlatformMarketDataFeed _feed;
    private readonly MockMarketService _market;
    private readonly MStockSessionSignal _sessionSignal;
    private readonly ILogger<MarketDataWorker> _log;
    private DateTimeOffset _lastGateLogUtc = DateTimeOffset.MinValue;

    public MarketDataWorker(
        IOptionsMonitor<ChartOptions> options,
        MStockAuthClient auth,
        PlatformCandlePipeline pipeline,
        MStockPlatformMarketDataFeed feed,
        MockMarketService market,
        MStockSessionSignal sessionSignal,
        ILogger<MarketDataWorker> log)
    {
        _options = options;
        _auth = auth;
        _pipeline = pipeline;
        _feed = feed;
        _market = market;
        _sessionSignal = sessionSignal;
        _log = log;
    }

    private ChartOptions ChartConfig => _options.CurrentValue;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            var chart = ChartConfig;
            if (!chart.PlatformWorkerEnabled)
            {
                LogWorkerGateState("PlatformWorkerEnabled=false");
                await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
                continue;
            }

            _log.LogInformation(
                "MarketDataWorker chart config: PlatformWorkerEnabled={Enabled} PlatformWorkerDemoTicks={DemoTicks} PlatformEquityLiveEnabled={EquityLive} PlatformEquityLiveMaxSymbols={EquityMax} DataPlane={DataPlane} Redis={Redis} Timescale={Timescale}",
                chart.PlatformWorkerEnabled,
                chart.PlatformWorkerDemoTicks,
                chart.PlatformEquityLiveEnabled,
                chart.PlatformEquityLiveMaxSymbols,
                chart.DataPlane,
                ChartPlatformConnectionLog.DescribeRedis(chart.RedisConnection),
                ChartPlatformConnectionLog.DescribeTimescale(chart.TimescaleConnection));

            await _pipeline.EnsureReadyAsync(stoppingToken);
            try
            {
                await Task.WhenAll(
                    RunFeedLoopAsync(stoppingToken),
                    RunDemoTicksAsync(stoppingToken));
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _log.LogError(ex, "MarketDataWorker parallel loop faulted; restarting after backoff.");
                await Task.Delay(TimeSpan.FromSeconds(3), stoppingToken);
            }
        }
    }

    private async Task RunFeedLoopAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            var chart = ChartConfig;
            var liveWindow = NseCashSession.IsLiveIntradayWindowNow();
            // Also keep WS open during MCX trading hours if commodity feed is enabled
            var mcxWindow = chart.PlatformCommodityLiveEnabled && McxTradingSession.IsLiveIntradayWindowNow();
            var canWs = _auth.HasSession && (liveWindow || mcxWindow || !chart.PlatformWorkerDemoTicks);
            if (!canWs)
            {
                LogWorkerGateState(
                    $"canWs=false HasSession={_auth.HasSession} LiveWindow={liveWindow} McxWindow={mcxWindow} DemoTicks={chart.PlatformWorkerDemoTicks}");
                await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken);
                continue;
            }

            if (!_auth.TryBuildWebSocketUri(out var uri))
            {
                LogWorkerGateState(
                    $"TryBuildWebSocketUri=false HasSession={_auth.HasSession} ApiKeyConfigured={_auth.IsApiKeyConfigured()}");
                await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
                continue;
            }

            if (!await _auth.RestSessionLooksValidAsync(stoppingToken))
            {
                LogWorkerGateState("m.Stock REST session invalid (stale token) — skip WS until fresh OTP");
                await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
                continue;
            }

            try
            {
                var gotAnyFrame = await RunConnectionAsync(uri, stoppingToken);
                if (!gotAnyFrame)
                {
                    if (!await _auth.RestSessionLooksValidAsync(stoppingToken))
                    {
                        _log.LogWarning(
                            "MarketDataWorker WS closed with zero frames and m.Stock REST session invalid — pausing WS until fresh OTP (Case B).");
                        await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken);
                        continue;
                    }

                    _log.LogWarning(
                        "MarketDataWorker WS closed with zero frames but REST session OK — backing off before reconnect (Case B).");
                    ChartPlatformMetrics.RecordWsReconnect();
                    await Task.Delay(TimeSpan.FromSeconds(10), stoppingToken);
                    continue;
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _log.LogWarning(ex, "MarketDataWorker WebSocket session ended; reconnecting.");
                ChartPlatformMetrics.RecordWsReconnect();
                await Task.Delay(TimeSpan.FromSeconds(3), stoppingToken);
            }
        }
    }

    private async Task<bool> RunConnectionAsync(Uri uri, CancellationToken ct)
    {
        var sessionRevision = _sessionSignal.Version;
        using var socket = new ClientWebSocket();
        socket.Options.KeepAliveInterval = TimeSpan.FromSeconds(20);
        await socket.ConnectAsync(uri, ct);
        StreamCoverageTracker.MarkGap();
        var wsTarget = $"{uri.Scheme}://{uri.Host}{uri.AbsolutePath}";
        _log.LogInformation(
            "MarketDataWorker m.Stock WebSocket connected to {WsUrl} (sessionRevision={Revision}, token …{TokenFingerprint}, query=API_KEY+ACCESS_TOKEN).",
            wsTarget,
            sessionRevision,
            _auth.SessionTokenFingerprint());

        if (!_auth.TryGetWebSocketLoginMessage(out var loginMessage))
        {
            _log.LogWarning("MarketDataWorker WS missing access token for LOGIN frame — closing.");
            return false;
        }

        _log.LogInformation(
            "MarketDataWorker WS outbound login: LOGIN:…{TokenFingerprint} (Type A session keep-alive).",
            _auth.SessionTokenFingerprint());
        await SendTextAsync(socket, loginMessage, ct);

        var modeJson = JsonSerializer.Serialize(new { a = "mode", v = new[] { "quote" } });
        _log.LogInformation("MarketDataWorker WS outbound mode: {Json}", modeJson);
        await SendJsonAsync(socket, modeJson, ct);
        await SendSubscribeBatchesAsync(socket, ct, logPayload: true);

        var lastSubscribe = DateTimeOffset.UtcNow;
        var lastTick = DateTimeOffset.UtcNow;
        var lastDiagFlush = DateTimeOffset.UtcNow;
        var lastSlowFrameLog = DateTimeOffset.MinValue;
        var ingest = new WsIngestDiagnostics();

        using var receiveBuffer = new MemoryStream(16 * 1024);
        var chunk = new byte[8192];

        while (socket.State == WebSocketState.Open && !ct.IsCancellationRequested)
        {
            if (!_auth.HasSession || _sessionSignal.Version != sessionRevision)
            {
                _log.LogInformation(
                    "MarketDataWorker closing WS for m.Stock session change (revision {Old} → {New}).",
                    sessionRevision,
                    _sessionSignal.Version);
                break;
            }

            if (DateTimeOffset.UtcNow - lastSubscribe >= SubscribeRefresh)
            {
                await SendSubscribeBatchesAsync(socket, ct, logPayload: false);
                lastSubscribe = DateTimeOffset.UtcNow;
            }

            using var readCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            readCts.CancelAfter(TimeSpan.FromSeconds(2));
            WebSocketReceiveResult result;
            try
            {
                result = await socket.ReceiveAsync(chunk, readCts.Token);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                ingest.ReadTimeouts++;
                if (DateTimeOffset.UtcNow - lastTick >= IdleReconnect)
                {
                    ingest.Flush(_log, "idle-reconnect");
                    _log.LogWarning("MarketDataWorker WebSocket idle; reconnecting.");
                    ChartPlatformMetrics.RecordWsReconnect();
                    break;
                }

                MaybeFlushIngestDiagnostics(ref lastDiagFlush, ingest);
                continue;
            }

            ingest.RecordFrame(result);
            ingest.MaybeLogFirstRawFrame(_log, result, chunk);

            if (result.MessageType == WebSocketMessageType.Close)
            {
                ingest.Flush(_log, "ws-close");
                var closePayload = result.Count > 0
                    ? Encoding.UTF8.GetString(chunk, 0, Math.Min(result.Count, 240))
                    : "";
                _log.LogWarning(
                    "MarketDataWorker WS Close frame from server (FrameCloseStatus={FrameStatus} FrameCloseDescription={FrameDescription} SocketCloseStatus={SocketStatus} SocketCloseDescription={SocketDescription} Payload={Payload}).",
                    result.CloseStatus,
                    result.CloseStatusDescription ?? "(none)",
                    socket.CloseStatus,
                    socket.CloseStatusDescription ?? "(none)",
                    string.IsNullOrEmpty(closePayload) ? "(empty)" : closePayload);
                ChartPlatformMetrics.RecordWsReconnect();
                break;
            }

            if (result.MessageType != WebSocketMessageType.Binary)
            {
                if (result.MessageType == WebSocketMessageType.Text && result.Count > 0 && result.EndOfMessage)
                {
                    ingest.TextMessages++;
                    var preview = Encoding.UTF8.GetString(chunk, 0, Math.Min(result.Count, 240));
                    ingest.MaybeLogFirstTextFrame(_log, preview);
                }

                MaybeFlushIngestDiagnostics(ref lastDiagFlush, ingest);
                continue;
            }

            if (result.Count == 0)
            {
                MaybeFlushIngestDiagnostics(ref lastDiagFlush, ingest);
                continue;
            }

            receiveBuffer.Write(chunk, 0, result.Count);
            if (!result.EndOfMessage)
            {
                continue;
            }

            var frameBytes = (int)receiveBuffer.Length;
            ingest.BinaryMessages++;
            ingest.BinaryBytes += frameBytes;

            var span = receiveBuffer.GetBuffer().AsSpan(0, frameBytes);
            var ticks = MStockTypeATickParser.ParseMessage(span);
            receiveBuffer.SetLength(0);
            ingest.ParseAttempts++;
            ingest.TicksParsed += ticks.Count;

            if (ticks.Count == 0)
            {
                ingest.ParseZero++;
                ingest.MaybeLogParseFailure(_log, span);
                MaybeFlushIngestDiagnostics(ref lastDiagFlush, ingest);
                continue;
            }

            lastTick = DateTimeOffset.UtcNow;
            var frameStarted = Stopwatch.GetTimestamp();
            await _market.IngestWebSocketTicksAsync(ticks, ct);
            foreach (var tick in ticks)
            {
                if (tick.Last <= 0)
                {
                    ingest.RejectedLastZero++;
                    continue;
                }

                if (!IndexUniverse.TryResolveBoardByInstrumentToken(tick.InstrumentToken, tick.Exchange, out var board))
                {
                    ingest.RejectedUnknownToken++;
                    ingest.MaybeLogUnknownToken(_log, tick);
                    continue;
                }

                if (!PlatformEquityLiveSupport.IsLivePlatformSymbol(board, ChartConfig))
                {
                    ingest.RejectedNotLiveSymbol++;
                    continue;
                }

                ingest.TicksAccepted++;
                _feed.RecordTick(tick.ExchangeTimestamp);
                await _pipeline.ProcessTickAsync(board, tick.Last, tick.Open, ct);
                _market.TryApplyWorkerBoardTick(board, tick.Last, tick.ExchangeTimestamp);
            }

            var frameElapsed = Stopwatch.GetElapsedTime(frameStarted);
            if (frameElapsed > SlowFrameThreshold && DateTimeOffset.UtcNow - lastSlowFrameLog > TimeSpan.FromMinutes(1))
            {
                lastSlowFrameLog = DateTimeOffset.UtcNow;
                _log.LogWarning(
                    "m.Stock feed handling is slow: {Ms:F0} ms for {Count} ticks. Prices will lag the exchange if this persists.",
                    frameElapsed.TotalMilliseconds,
                    ticks.Count);
            }

            MaybeFlushIngestDiagnostics(ref lastDiagFlush, ingest);
        }

        ingest.Flush(_log, "connection-end");
        var gotAnyFrame = ingest.BinaryMessages > 0 || ingest.TextMessages > 0;

        if (socket.State == WebSocketState.Open)
        {
            try
            {
                await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "shutdown", CancellationToken.None);
            }
            catch
            {
                // ignore
            }
        }

        return gotAnyFrame;
    }

    private async Task RunDemoTicksAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            var chart = ChartConfig;
            if (!chart.PlatformWorkerEnabled || !chart.PlatformWorkerDemoTicks)
            {
                await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken);
                continue;
            }

            if (NseCashSession.IsLiveIntradayWindowNow() && _auth.HasSession)
            {
                await Task.Delay(DemoTickInterval, stoppingToken);
                continue;
            }

            foreach (var symbol in PlatformCandlePipeline.PlatformSymbols)
            {
                _feed.RecordTick();
                try
                {
                    await _pipeline.ProcessDemoTickAsync(symbol, stoppingToken);
                }
                catch (Exception ex)
                {
                    _log.LogError(ex, "MarketDataWorker demo tick failed for {Symbol}; continuing cycle.", symbol);
                }
            }

            await Task.Delay(DemoTickInterval, stoppingToken);
        }
    }

    private async Task SendSubscribeBatchesAsync(ClientWebSocket socket, CancellationToken ct, bool logPayload)
    {
        var chart = ChartConfig;
        var tokens = PlatformEquityLiveSupport.BuildWorkerInstrumentTokens(chart);
        var batches = PlatformEquityLiveSupport.BatchSubscribeTokens(tokens);
        foreach (var batch in batches)
        {
            var json = JsonSerializer.Serialize(new { a = "subscribe", v = batch });
            if (logPayload)
            {
                _log.LogInformation("MarketDataWorker WS outbound subscribe: {Json}", json);
            }

            await SendJsonAsync(socket, json, ct);
        }

        if (chart.PlatformEquityLiveEnabled)
        {
            var missing = PlatformEquityLiveSupport.CountLiveEquitiesMissingTokens(chart);
            _log.LogInformation(
                "MarketDataWorker subscribe: tokenCount={TokenCount} batches={Batches} equityLiveCap={Cap} equitiesMissingToken={Missing}",
                tokens.Count,
                batches.Count,
                chart.PlatformEquityLiveMaxSymbols,
                missing);
        }
        else
        {
            _log.LogDebug("MarketDataWorker subscribe: index tokenCount={TokenCount}", tokens.Count);
        }
    }

    private static async Task SendJsonAsync(ClientWebSocket socket, string json, CancellationToken ct)
    {
        var bytes = Encoding.UTF8.GetBytes(json);
        await socket.SendAsync(bytes, WebSocketMessageType.Text, true, ct);
    }

    private static async Task SendTextAsync(ClientWebSocket socket, string text, CancellationToken ct)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        await socket.SendAsync(bytes, WebSocketMessageType.Text, true, ct);
    }

    private void MaybeFlushIngestDiagnostics(ref DateTimeOffset lastFlush, WsIngestDiagnostics ingest)
    {
        if (DateTimeOffset.UtcNow - lastFlush < TimeSpan.FromMinutes(1))
        {
            return;
        }

        ingest.Flush(_log, "1m-window");
        lastFlush = DateTimeOffset.UtcNow;
    }

    private void LogWorkerGateState(string reason)
    {
        var now = DateTimeOffset.UtcNow;
        if (now - _lastGateLogUtc < TimeSpan.FromSeconds(60))
        {
            return;
        }

        _lastGateLogUtc = now;
        var chart = ChartConfig;
        _log.LogWarning(
            "MarketDataWorker state: {Reason} PlatformWorkerEnabled={PlatformWorkerEnabled} HasSession={HasSession} CanWs={CanWs} LiveWindow={LiveWindow} DemoTicks={DemoTicks} PlatformEquityLiveEnabled={EquityLive} EquityMax={EquityMax}",
            reason,
            chart.PlatformWorkerEnabled,
            _auth.HasSession,
            _auth.HasSession && (NseCashSession.IsLiveIntradayWindowNow() || !chart.PlatformWorkerDemoTicks),
            NseCashSession.IsLiveIntradayWindowNow(),
            chart.PlatformWorkerDemoTicks,
            chart.PlatformEquityLiveEnabled,
            chart.PlatformEquityLiveMaxSymbols);
    }

    /// <summary>1D.1 triage — where WS bytes become platform ticks (logged every ~1 min).</summary>
    private sealed class WsIngestDiagnostics
    {
        private bool _loggedTextSample;
        private bool _loggedParseZeroSample;
        private bool _loggedFirstRawFrame;

        public long BinaryMessages;
        public long BinaryBytes;
        public long TextMessages;
        public long ReadTimeouts;
        public long ParseAttempts;
        public long ParseZero;
        public long TicksParsed;
        public long TicksAccepted;
        public long RejectedLastZero;
        public long RejectedUnknownToken;
        public long RejectedNotLiveSymbol;

        private readonly HashSet<int> _unknownTokenIds = new();
        private readonly List<string> _unknownTokenSamples = new();

        public void MaybeLogUnknownToken(ILogger log, MStockWebSocketTick tick)
        {
            if (_unknownTokenIds.Count >= 20 && !_unknownTokenIds.Contains(tick.InstrumentToken))
            {
                return;
            }

            if (!_unknownTokenIds.Add(tick.InstrumentToken))
            {
                return;
            }

            _unknownTokenSamples.Add(
                $"token={tick.InstrumentToken} exchange={tick.Exchange} last={tick.Last}");
            if (_unknownTokenSamples.Count == 1)
            {
                log.LogWarning(
                    "MarketDataWorker WS ingest unknownToken (first): {Sample} — compare to PlatformEquityLiveSupport.BuildWorkerInstrumentTokens()",
                    _unknownTokenSamples[0]);
            }
            else if (_unknownTokenSamples.Count == 20)
            {
                log.LogWarning(
                    "MarketDataWorker WS ingest unknownToken samples (20): {Samples}",
                    string.Join("; ", _unknownTokenSamples));
            }
        }

        public void RecordFrame(WebSocketReceiveResult result)
        {
            if (result.MessageType == WebSocketMessageType.Binary && result.Count > 0)
            {
                // counted on complete binary message
            }
        }

        public void MaybeLogFirstRawFrame(ILogger log, WebSocketReceiveResult result, byte[] chunk)
        {
            if (_loggedFirstRawFrame)
            {
                return;
            }

            _loggedFirstRawFrame = true;
            var preview = result.MessageType == WebSocketMessageType.Text && result.Count > 0
                ? Encoding.UTF8.GetString(chunk, 0, Math.Min(result.Count, 240))
                : result.Count > 0
                    ? Convert.ToHexString(chunk.AsSpan(0, Math.Min(result.Count, 32)))
                    : "(empty)";
            if (result.MessageType == WebSocketMessageType.Close)
            {
                log.LogWarning(
                    "MarketDataWorker WS first inbound frame: Type=Close Count={Count} FrameCloseStatus={FrameStatus} FrameCloseDescription={FrameDescription} Payload={Preview}",
                    result.Count,
                    result.CloseStatus,
                    result.CloseStatusDescription ?? "(none)",
                    preview);
            }
            else
            {
                log.LogWarning(
                    "MarketDataWorker WS first inbound frame: Type={MessageType} Count={Count} EndOfMessage={EndOfMessage} Preview={Preview}",
                    result.MessageType,
                    result.Count,
                    result.EndOfMessage,
                    preview);
            }
        }

        public void MaybeLogFirstTextFrame(ILogger log, string preview)
        {
            if (_loggedTextSample)
            {
                return;
            }

            _loggedTextSample = true;
            log.LogWarning(
                "MarketDataWorker WS ingest DROP-POINT? non-binary Text frame (quote mode expects Binary). Preview={Preview}",
                preview.Length > 200 ? preview[..200] + "…" : preview);
        }

        public void MaybeLogParseFailure(ILogger log, ReadOnlySpan<byte> payload)
        {
            if (_loggedParseZeroSample || payload.Length == 0)
            {
                return;
            }

            _loggedParseZeroSample = true;
            var hex = Convert.ToHexString(payload[..Math.Min(payload.Length, 32)]);
            log.LogWarning(
                "MarketDataWorker WS ingest DROP-POINT: binary frame {FrameBytes}B → MStockTypeATickParser returned 0 ticks. HeadHex={HeadHex}",
                payload.Length,
                hex);
        }

        public void Flush(ILogger log, string reason)
        {
            if (BinaryMessages == 0 && TextMessages == 0 && ParseAttempts == 0 && ReadTimeouts == 0)
            {
                return;
            }

            var rejected = RejectedLastZero + RejectedUnknownToken + RejectedNotLiveSymbol;
            string firstDrop;
            if (BinaryMessages == 0 && TextMessages > 0)
            {
                firstDrop = "frames: Text-only (Binary=0) — parser never runs";
            }
            else if (BinaryMessages > 0 && TicksParsed == 0)
            {
                firstDrop = "parse: binary frames received but TicksParsed=0";
            }
            else if (TicksParsed > 0 && TicksAccepted == 0)
            {
                firstDrop = rejected > 0
                    ? "filter: parsed>0 but accepted=0 (token/symbol/live set)"
                    : "filter: parsed>0 accepted=0 (unknown)";
            }
            else if (TicksAccepted > 0)
            {
                firstDrop = "ok: ticks reaching ProcessTickAsync";
            }
            else
            {
                firstDrop = "idle: timeouts only or partial frames";
            }

            var unknownPreview = _unknownTokenSamples.Count > 0
                ? string.Join("; ", _unknownTokenSamples.Take(Math.Min(20, _unknownTokenSamples.Count)))
                : "(none)";

            log.LogWarning(
                "MarketDataWorker WS ingest ({Reason}): binaryMsg={BinaryMessages} binaryBytes={BinaryBytes} textMsg={TextMessages} readTimeouts={ReadTimeouts} parseAttempts={ParseAttempts} parseZero={ParseZero} ticksParsed={TicksParsed} ticksAccepted={TicksAccepted} rejected(last0={RejectedLastZero}, unknownToken={RejectedUnknownToken}, notLive={RejectedNotLiveSymbol}) unknownSamples={UnknownSamples} firstDrop={FirstDrop}",
                reason,
                BinaryMessages,
                BinaryBytes,
                TextMessages,
                ReadTimeouts,
                ParseAttempts,
                ParseZero,
                TicksParsed,
                TicksAccepted,
                RejectedLastZero,
                RejectedUnknownToken,
                RejectedNotLiveSymbol,
                unknownPreview,
                firstDrop);
        }
    }
}