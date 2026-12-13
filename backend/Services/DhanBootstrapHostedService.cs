using TradeWithBeast.Broker;

namespace TradeWithBeast.Services;

/// <summary>Preloads Dhan scrip master and primes board LTP + Sabo zones so the UI is full on first paint.</summary>
public sealed class DhanBootstrapHostedService : BackgroundService
{
    private readonly DhanOptions _options;
    private readonly DhanReferenceFeed _dhan;
    private readonly DhanScripMaster _scrip;
    private readonly MockMarketService _market;
    private readonly ILogger<DhanBootstrapHostedService> _log;

    public DhanBootstrapHostedService(
        DhanOptions options,
        DhanReferenceFeed dhan,
        DhanScripMaster scrip,
        MockMarketService market,
        ILogger<DhanBootstrapHostedService> log)
    {
        _options = options;
        _dhan = dhan;
        _scrip = scrip;
        _market = market;
        _log = log;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_options.Enabled)
        {
            return;
        }

        await Task.Delay(TimeSpan.FromMilliseconds(600), stoppingToken);
        try
        {
            _scrip.WarmUp();
            await _market.BootstrapDhanMarketAsync(stoppingToken);
            _log.LogInformation(
                "Dhan bootstrap finished ({Quotes} quotes in cache).",
                _dhan.CachedQuotesSnapshot().Count);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "Dhan bootstrap failed; live poll will continue retrying.");
        }
    }
}