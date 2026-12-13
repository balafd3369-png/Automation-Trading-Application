namespace TradeWithBeast.Services;

/// <summary>Re-validates Sabo zone inputs during the cash session so B1/B2/S1/S2 stay trade-safe.</summary>
public sealed class ZoneDailyVerificationHostedService : BackgroundService
{
    private readonly MockMarketService _market;
    private readonly ILogger<ZoneDailyVerificationHostedService> _log;
    private DateOnly _lastFullPass = DateOnly.MinValue;

    public ZoneDailyVerificationHostedService(
        MockMarketService market,
        ILogger<ZoneDailyVerificationHostedService> log)
    {
        _market = market;
        _log = log;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await _market.RunZoneConsistencyPassAsync(fullPass: true, stoppingToken);
        await Task.Delay(TimeSpan.FromSeconds(12), stoppingToken);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var ist = IndiaStandardTime.Zone;
                var now = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, ist);
                var today = DateOnly.FromDateTime(now.Date);
                var minutes = now.Hour * 60 + now.Minute;
                var inSession = minutes is >= 9 * 60 + 12 and <= 15 * 60 + 35;
                if (inSession)
                {
                    var fullPass = _lastFullPass != today && minutes >= 9 * 60 + 16;
                    await _market.RunZoneConsistencyPassAsync(fullPass, stoppingToken);
                    if (fullPass)
                    {
                        _lastFullPass = today;
                    }
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _log.LogDebug(ex, "Zone daily verification tick failed.");
            }

            await Task.Delay(TimeSpan.FromMinutes(5), stoppingToken);
        }
    }
}