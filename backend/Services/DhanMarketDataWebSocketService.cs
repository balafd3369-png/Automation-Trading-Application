using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using TradeWithBeast.Broker;

namespace TradeWithBeast.Services;

/// <summary>
/// DhanHQ Data API live feed WebSocket → board LTP + SignalR chart updates (replaces REST poll when healthy).
/// </summary>
public sealed class DhanMarketDataWebSocketService : BackgroundService
{
    private const int SubscribeQuoteRequestCode = 17;
    private static readonly TimeSpan SubscribeRefresh = TimeSpan.FromSeconds(45);
    private static readonly TimeSpan IdleReconnect = TimeSpan.FromSeconds(50);

    private readonly DhanReferenceFeed _dhan;
    private readonly MockMarketService _market;
    private readonly DhanMarketDataWebSocketHealth _health;
    private readonly ILogger<DhanMarketDataWebSocketService> _log;

    public DhanMarketDataWebSocketService(
        DhanReferenceFeed dhan,
        MockMarketService market,
        DhanMarketDataWebSocketHealth health,
        ILogger<DhanMarketDataWebSocketService> log)
    {
        _dhan = dhan;
        _market = market;
        _health = health;
        _log = log;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            if (!_dhan.UseWebSocketLtp)
            {
                _health.Clear();
                await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
                continue;
            }

            if (!NseCashSession.IsLiveIntradayWindowNow())
            {
                _health.Clear();
                await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken);
                continue;
            }

            if (!_dhan.TryBuildMarketFeedWebSocketUri(out var uri))
            {
                await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
                continue;
            }

            try
            {
                await RunConnectionAsync(uri, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _log.LogWarning(ex, "Dhan market WebSocket session ended; reconnecting.");
                _health.Clear();
                await Task.Delay(TimeSpan.FromSeconds(3), stoppingToken);
            }
        }
    }

    private async Task RunConnectionAsync(Uri uri, CancellationToken ct)
    {
        using var socket = new ClientWebSocket();
        socket.Options.KeepAliveInterval = TimeSpan.FromSeconds(10);
        await socket.ConnectAsync(uri, ct);
        _health.SetConnected(true);
        _log.LogInformation("Dhan market WebSocket connected.");

        await SubscribeAllAsync(socket, ct);
        var lastSubscribe = DateTimeOffset.UtcNow;
        var lastTick = DateTimeOffset.UtcNow;

        using var receiveBuffer = new MemoryStream(64 * 1024);
        var chunk = new byte[16384];

        while (socket.State == WebSocketState.Open && !ct.IsCancellationRequested)
        {
            if (DateTimeOffset.UtcNow - lastSubscribe >= SubscribeRefresh)
            {
                await SubscribeAllAsync(socket, ct);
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
                if (DateTimeOffset.UtcNow - lastTick >= IdleReconnect)
                {
                    _log.LogDebug("Dhan WebSocket idle; reconnecting.");
                    break;
                }

                continue;
            }

            if (result.MessageType == WebSocketMessageType.Close)
            {
                break;
            }

            if (result.MessageType != WebSocketMessageType.Binary || result.Count == 0)
            {
                continue;
            }

            receiveBuffer.Write(chunk, 0, result.Count);
            if (!result.EndOfMessage)
            {
                continue;
            }

            var ticks = DhanMarketFeedPacketParser.ParseMessage(receiveBuffer.GetBuffer().AsSpan(0, (int)receiveBuffer.Length));
            receiveBuffer.SetLength(0);
            if (ticks.Count > 0)
            {
                lastTick = DateTimeOffset.UtcNow;
                _health.RecordTick();
                await _market.IngestDhanWebSocketTicksAsync(ticks, ct);
            }
        }

        _health.Clear();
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
    }

    private async Task SubscribeAllAsync(ClientWebSocket socket, CancellationToken ct)
    {
        var instruments = _market.GetDhanWebSocketInstruments();
        if (instruments.Count == 0)
        {
            return;
        }

        for (var i = 0; i < instruments.Count; i += 100)
        {
            var batch = instruments.Skip(i).Take(100).ToList();
            var payload = new
            {
                RequestCode = SubscribeQuoteRequestCode,
                InstrumentCount = batch.Count,
                InstrumentList = batch.Select(x => new
                {
                    ExchangeSegment = x.ExchangeSegment,
                    SecurityId = x.SecurityId,
                }).ToList(),
            };
            await SendJsonAsync(socket, payload, ct);
        }

        _log.LogDebug("Dhan WebSocket subscribed to {Count} instruments (quote mode).", instruments.Count);
    }

    private static async Task SendJsonAsync(ClientWebSocket socket, object payload, CancellationToken ct)
    {
        var json = JsonSerializer.Serialize(payload);
        var bytes = Encoding.UTF8.GetBytes(json);
        await socket.SendAsync(bytes, WebSocketMessageType.Text, true, ct);
    }
}