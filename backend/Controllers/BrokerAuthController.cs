using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using TradeWithBeast.Authorization;
using TradeWithBeast.Broker;
using TradeWithBeast.Models;
using TradeWithBeast.Services;

namespace TradeWithBeast.Controllers;

[ApiController]
[Route("api/broker")]
    public sealed class BrokerAuthController : ControllerBase
    {
    private readonly BrokerConnectionManager _brokers;
    private readonly MStockAuthClient _mstock;
    private readonly MockMarketService _market;
    private readonly TradingPlatformOptions _platform;
    private readonly DhanReferenceFeed _dhan;
    private readonly DhanMarketDataWebSocketHealth _dhanWsHealth;
    private readonly MStockMarketDataWebSocketHealth _mstockWsHealth;
    private readonly ICurrentUserAccessor _currentUser;

    public BrokerAuthController(
        BrokerConnectionManager brokers,
        MStockAuthClient mstock,
        MockMarketService market,
        TradingPlatformOptions platform,
        DhanReferenceFeed dhan,
        DhanMarketDataWebSocketHealth dhanWsHealth,
        MStockMarketDataWebSocketHealth mstockWsHealth,
        ICurrentUserAccessor currentUser)
    {
        _brokers = brokers;
        _mstock = mstock;
        _market = market;
        _platform = platform;
        _dhan = dhan;
        _dhanWsHealth = dhanWsHealth;
        _mstockWsHealth = mstockWsHealth;
        _currentUser = currentUser;
    }

    public sealed record OtpBody(string Otp, string? ApiKey);

    public sealed record OtpSendBody(string? Username, string? Password, string? ApiKey);

    /// <summary>Bar-by-bar OHLC diff: served chart vs raw Dhan for one IST session day.</summary>
    [HttpGet("dhan-candle-compare")]
    public async Task<IActionResult> DhanCandleCompare(
        [FromQuery] string name = "NIFTY",
        [FromQuery] string interval = "5minute",
        [FromQuery] string day = "2026-11-20",
        CancellationToken ct = default)
    {
        if (!_dhan.CanLoadCharts(name))
        {
            return Ok(new { board = name, canLoad = false, message = "Dhan charts unavailable for this symbol." });
        }

        if (!DateTime.TryParse(day, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var sessionDay))
        {
            return BadRequest(new { message = "day must be yyyy-MM-dd" });
        }

        var ist = IndiaStandardTime.Zone;
        var from = ChartSessionMerger.SessionStartIst(sessionDay);
        var to = from.AddHours(6).AddMinutes(30);
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(ct);
        budget.CancelAfter(TimeSpan.FromSeconds(25));

        List<DayCandle> dhan;
        try
        {
            dhan = (await _dhan.GetBoardCandlesAsync(name, interval, from.AddDays(-1), to.AddDays(1), budget.Token))
                .Where(c => TimeZoneInfo.ConvertTime(c.Time, ist).Date == sessionDay.Date)
                .OrderBy(c => c.Time)
                .ToList();
        }
        catch (OperationCanceledException)
        {
            dhan = [];
        }

        var served = await _market.ChartAsync(name, interval, budget.Token, ChartLoadDepth.Full);
        var chartDay = served?.Candles
            .Where(b => NseCashSession.BarIstDate(b.Time) == DateOnly.FromDateTime(sessionDay))
            .OrderBy(b => b.Time)
            .ToList() ?? [];

        var dhanMap = ChartSessionMerger
            .ToBars(dhan)
            .GroupBy(b => b.Time)
            .ToDictionary(g => g.Key, g => g.Last());
        var chartMap = chartDay.GroupBy(b => b.Time).ToDictionary(g => g.Key, g => g.Last());

        var mismatches = new List<object>();
        foreach (var key in dhanMap.Keys.Union(chartMap.Keys).OrderBy(k => k))
        {
            dhanMap.TryGetValue(key, out var d);
            chartMap.TryGetValue(key, out var c);
            if (d is null || c is null)
            {
                mismatches.Add(new
                {
                    ist = TimeZoneInfo.ConvertTime(DateTimeOffset.FromUnixTimeSeconds(key), ist)
                        .ToString("HH:mm", CultureInfo.InvariantCulture),
                    missing = d is null ? "dhan" : "chart",
                });
                continue;
            }

            if (Math.Abs(d.Open - c.Open) > 0.05m
                || Math.Abs(d.High - c.High) > 0.05m
                || Math.Abs(d.Low - c.Low) > 0.05m
                || Math.Abs(d.Close - c.Close) > 0.05m)
            {
                mismatches.Add(new
                {
                    ist = TimeZoneInfo.ConvertTime(DateTimeOffset.FromUnixTimeSeconds(key), ist)
                        .ToString("HH:mm", CultureInfo.InvariantCulture),
                    dhan = new[] { d.Open, d.High, d.Low, d.Close },
                    chart = new[] { c.Open, c.High, c.Low, c.Close },
                });
            }
        }

        return Ok(new
        {
            board = name,
            interval,
            day = sessionDay.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            dhanBars = dhanMap.Count,
            chartBars = chartMap.Count,
            matched = dhanMap.Count == chartMap.Count && mismatches.Count == 0,
            mismatchCount = mismatches.Count,
            mismatches = mismatches.Take(24),
            dhanLastError = _dhan.LastChartsApiError,
            chartSource = served?.ChartSource.ToString(),
            hint = mismatches.Count == 0
                ? "Chart OHLC matches Dhan for this session (compare same IST time on tv.dhan.co)."
                : "OHLC differs — refresh chart cache or wait for rate-limit cooldown.",
        });
    }

    /// <summary>Structured Dhan parity validation (PASS/FAIL + OHLC diffs).</summary>
    [HttpGet("dhan-parity-validate")]
    public async Task<IActionResult> DhanParityValidate(
        [FromQuery] string name = "NIFTY",
        [FromQuery] string interval = "5minute",
        [FromQuery] string day = "",
        CancellationToken ct = default)
    {
        if (!_dhan.CanLoadCharts(name))
        {
            return Ok(new { status = "FAIL", message = "Dhan charts unavailable for this symbol." });
        }

        var ist = IndiaStandardTime.Zone;
        var sessionDay = string.IsNullOrWhiteSpace(day)
            ? NseCashSession.IstToday()
            : DateOnly.Parse(day, CultureInfo.InvariantCulture);
        var from = ChartSessionMerger.SessionStartIst(sessionDay.ToDateTime(TimeOnly.MinValue));
        var to = from.AddHours(6).AddMinutes(30);

        var dhan = (await _dhan.GetBoardCandlesAsync(name, interval, from.AddDays(-1), to.AddDays(1), ct))
            .Where(c => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(c.Time, ist).Date) == sessionDay)
            .ToList();
        var dhanBars = ChartSessionMerger.ToBars(dhan);

        var served = await _market.ChartAsync(name, interval, ct, ChartLoadDepth.Full);
        var chartDay = served?.Candles
            .Where(b => NseCashSession.BarIstDate(b.Time) == sessionDay)
            .OrderBy(b => b.Time)
            .ToList() ?? [];

        var result = ChartDhanParity.ValidateAgainstDhan(chartDay, dhanBars);
        return Ok(new
        {
            status = result.Status,
            chartBars = result.ChartBars,
            dhanBars = result.DhanBars,
            chartSource = served?.ChartSource.ToString(),
            differences = result.Differences.Take(32).Select(d => new
            {
                timeUnix = d.TimeUnix,
                kind = d.Kind,
                dhan = d.Dhan is null
                    ? null
                    : new[] { d.Dhan.Open, d.Dhan.High, d.Dhan.Low, d.Dhan.Close },
                chart = d.Chart is null
                    ? null
                    : new[] { d.Chart.Open, d.Chart.High, d.Chart.Low, d.Chart.Close },
            }),
        });
    }

    [HttpGet("dhan-chart-probe")]
    public async Task<IActionResult> DhanChartProbe([FromQuery] string name = "NIFTY", CancellationToken ct = default)
    {
        if (!_dhan.CanLoadCharts(name))
        {
            return Ok(new
            {
                board = name,
                canLoad = false,
                message = "Dhan chart credentials or flags are off for this symbol.",
            });
        }

        var nowIst = ChartSessionMerger.IstNow();
        var ist = IndiaStandardTime.Zone;
        var fromIntra = new DateTimeOffset(
            DateTime.SpecifyKind(nowIst.Date.AddDays(-5).AddHours(9).AddMinutes(15), DateTimeKind.Unspecified),
            ist.GetUtcOffset(nowIst));
        var fromDaily = new DateTimeOffset(
            DateTime.SpecifyKind(nowIst.Date.AddDays(-28).AddHours(9).AddMinutes(15), DateTimeKind.Unspecified),
            ist.GetUtcOffset(nowIst));

        // One lightweight window so the probe itself does not trip DH-904 rate limits.
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(ct);
        budget.CancelAfter(TimeSpan.FromSeconds(8));
        var lastSession = NseCashSession.LastTradedSessionDate().ToDateTime(TimeOnly.MinValue);
        var sessionFrom = ChartSessionMerger.SessionStartIst(lastSession);
        var toIst = NseCashSession.IsLiveIntradayWindowNow()
            ? nowIst
            : ChartSessionMerger.SessionEndIst(lastSession);
        List<DayCandle> five;
        try
        {
            five = (await _dhan.GetBoardCandlesAsync(name, "5minute", sessionFrom, toIst, budget.Token)).ToList();
        }
        catch (OperationCanceledException)
        {
            five = [];
        }

        return Ok(new
        {
            board = name,
            canLoad = true,
            fiveMinuteBars = five.Count,
            fromIntra = sessionFrom.ToString("yyyy-MM-dd HH:mm:ss"),
            toIst = toIst.ToString("yyyy-MM-dd HH:mm:ss"),
            hint = five.Count == 0
                ? "No Dhan OHLC for today's session — wait 1 minute after restarts, or check Data API access on the Dhan portal."
                : null,
            lastError = _dhan.LastChartsApiError,
        });
    }

    [HttpGet("capabilities")]
    public IActionResult Capabilities()
    {
        var dhanDisplay = _dhan.PreferDhanForDisplay && _dhan.IsActive;
        var mstockWs = _mstockWsHealth.ReceivedWithin(TimeSpan.FromSeconds(15));
        var dhanWs = _dhanWsHealth.IsHealthy(TimeSpan.FromSeconds(15));
        return Ok(new
        {
            version = 3,
            mstockOtp = !_brokers.UsesDhan,
            dhanOnly = _brokers.UsesDhan,
            brokerConnected = _brokers.HasSession,
            brokerProvider = _brokers.ActiveProviderId,
            apiKeyConfigured = _mstock.IsApiKeyConfigured(),
            dhanReferenceConfigured = _dhan.IsActive,
            dhanAuthOk = _dhan.IsActive
                && (_dhan.LastChartsApiError is null
                    || (!_dhan.LastChartsApiError.Contains("DH-901", StringComparison.OrdinalIgnoreCase)
                        && !_dhan.LastChartsApiError.Contains("Invalid_Authentication", StringComparison.OrdinalIgnoreCase))),
            dhanLastError = _dhan.LastChartsApiError,
            dhanReferenceHealthy = _dhan.IsActive
                && (_dhan.PreferDhanForDisplay || _dhan.IsLtpFeedHealthy),
            dhanDisplayPrimary = dhanDisplay,
            dhanWebSocketLive = dhanWs,
            mstockWebSocketLive = mstockWs,
            chartBehavior = dhanDisplay
                ? new
                {
                    indexToday = dhanWs ? "websocket-ticks" : "dhan-rest",
                    indexHistory = "dhan-rest",
                    ltp = dhanWs ? "websocket" : "dhan-rest-poll",
                }
                : new
                {
                    indexToday = mstockWs ? "mstock-websocket" : "mstock-rest",
                    indexHistory = "mstock-rest",
                    ltp = mstockWs ? "mstock-websocket" : "mstock-rest",
                },
            subscriptionNote = dhanDisplay
                ? "Dhan Data API covers this app. TradingView subscription is not required for Trade With Beast."
                : "m.Stock OTP session — prices, charts, and options use m.Stock (live WebSocket in market hours).",
            futuresEnabled = _platform.FuturesEnabled,
            defaultInstrumentType = InstrumentTypeNormalizer.DefaultApiValue(),
        });
    }

    [HttpGet("providers")]
    public IActionResult Providers() =>
        Ok(_brokers.Providers.Select(provider => new
        {
            id = provider.Id,
            displayName = provider.DisplayName,
            authKind = provider.AuthKind.ToString(),
            exchanges = provider.SupportedExchanges,
        }));

    [HttpPost("otp/send")]
    [AdminAuthorize]
    public async Task<IActionResult> SendOtp([FromBody] OtpSendBody? body, CancellationToken ct)
    {
        if (_brokers.UsesDhan)
        {
            return Ok(new
            {
                status = "success",
                connected = _brokers.HasSession,
                message = "Dhan mode: market data and orders use server Dhan credentials (no m.Stock OTP).",
                provider = BrokerIds.Dhan,
            });
        }

        _brokers.SetActiveProvider(BrokerIds.MStock);
        try
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
            deadline.CancelAfter(TimeSpan.FromSeconds(28));
            var result = await _mstock.SendOtpAsync(body?.Username, body?.Password, body?.ApiKey, deadline.Token);
            var ok = MStockJson.IsOtpSendAcknowledged(result);
            var message = MStockJson.ReadMessage(result);
            if (!ok && string.IsNullOrWhiteSpace(message))
            {
                message = "m.Stock did not confirm OTP delivery. Check user ID, password, and API key.";
            }

            if (ok && string.IsNullOrWhiteSpace(message))
            {
                message = "OTP sent to your m.Stock registered mobile number.";
            }

            return Ok(new { status = ok ? "success" : "error", message, provider = BrokerIds.MStock });
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return Ok(new
            {
                status = "success",
                message = "OTP request is taking longer than usual. If SMS arrived on your phone, enter it below.",
                provider = BrokerIds.MStock,
            });
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
            return Ok(new
            {
                status = "success",
                message = "m.Stock is slow to respond. If SMS arrived on your phone, enter the OTP below and click Submit.",
                provider = BrokerIds.MStock,
            });
        }
        catch (InvalidOperationException ex)
        {
            return Ok(new
            {
                status = "error",
                message = ex.Message,
                provider = BrokerIds.MStock,
            });
        }
        catch (HttpRequestException ex)
        {
            return Ok(new
            {
                status = "error",
                message = ex.Message,
                provider = BrokerIds.MStock,
            });
        }
        catch (Exception ex)
        {
            return Ok(new
            {
                status = "error",
                message = $"OTP request failed: {ex.Message}",
                provider = BrokerIds.MStock,
            });
        }
    }

    [HttpPost("otp/verify")]
    [AdminAuthorize]
    public async Task<IActionResult> VerifyOtp([FromBody] OtpBody body, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(body.Otp))
        {
            return BadRequest(new { status = "error", message = "OTP is required." });
        }

        _brokers.SetActiveProvider(BrokerIds.MStock);
        try
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
            deadline.CancelAfter(TimeSpan.FromSeconds(28));
            var result = await _mstock.VerifyOtpAsync(body.Otp, body.ApiKey, deadline.Token);
            if (_brokers.HasSession)
            {
                _brokers.OnMStockSessionEstablished();
                _ = Task.Run(() => _market.NotifyBrokerSessionEstablished());
                return Ok(new
                {
                    status = "success",
                    connected = true,
                    provider = BrokerIds.MStock,
                    displayName = _mstock.DisplayName,
                    message = "m.Stock session is active until midnight.",
                });
            }

            var message = MStockJson.ReadMessage(result)
                ?? "OTP verify failed. Click Request OTP again and use only the latest SMS code.";
            return Ok(new { status = "error", connected = false, provider = BrokerIds.MStock, message });
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return Ok(new
            {
                status = "error",
                connected = _brokers.HasSession,
                provider = BrokerIds.MStock,
                message = "OTP verify timed out. If the board shows live prices, you are connected; otherwise request a fresh OTP.",
            });
        }
        catch (HttpRequestException ex)
        {
            return Ok(new
            {
                status = "error",
                connected = _brokers.HasSession,
                provider = BrokerIds.MStock,
                message = ex.Message,
            });
        }
        catch (Exception ex)
        {
            return Ok(new
            {
                status = "error",
                connected = _brokers.HasSession,
                provider = BrokerIds.MStock,
                message = $"OTP verify failed: {ex.Message}",
            });
        }
    }

    [HttpGet("session")]
    public async Task<IActionResult> Session(CancellationToken ct)
    {
        var market = _brokers.Market;
        var hasStoredToken = market.HasSession;
        bool? restSessionValid = null;
        var connected = hasStoredToken;
        if (hasStoredToken && !_brokers.UsesDhan)
        {
            restSessionValid = await _mstock.RestSessionLooksValidAsync(ct);
            connected = restSessionValid == true;
            hasStoredToken = market.HasSession;
        }

        decimal? availableFunds = null;
        decimal? utilizedFunds = null;
        if (connected)
        {
            var funds = await market.GetFundSummaryAsync(ct);
            if (funds is not null)
            {
                availableFunds = funds.AvailableBalance;
                utilizedFunds = funds.AmountUtilized;
            }
        }

        return Ok(new
        {
            connected,
            hasStoredToken = hasStoredToken && !_brokers.UsesDhan,
            provider = connected ? _brokers.ActiveProviderId : null,
            displayName = connected ? market.DisplayName : null,
            availableFunds,
            utilizedFunds,
            restSessionValid,
            mstockTokenFingerprint = !_brokers.UsesDhan && market.HasSession
                ? _mstock.SessionTokenFingerprint()
                : null,
            canManageSession = string.Equals(_currentUser.Role, UserRoles.Admin, StringComparison.Ordinal),
        });
    }

    [HttpPost("session/clear")]
    [AdminAuthorize]
    public IActionResult ClearSession()
    {
        _brokers.ClearActiveSession();
        return Ok(new
        {
            status = "success",
            connected = false,
            message =
                "m.Stock disconnected. Platform worker will drop the old WebSocket token. "
                + "Request OTP and Submit to connect again (admin only).",
        });
    }
}
