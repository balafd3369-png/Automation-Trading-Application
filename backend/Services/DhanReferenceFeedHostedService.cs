using TradeWithBeast.Broker;

namespace TradeWithBeast.Services;

/// <summary>Polls Dhan index OHLC (~1 req/s rate limit) and updates board/chart LTP.</summary>
public sealed class DhanReferenceFeedHostedService : BackgroundService
{
    private readonly DhanReferenceFeed _dhan;
    private readonly MockMarketService _market;
    private readonly DhanMarketDataWebSocketHealth? _wsHealth;
    private readonly ILogger<DhanReferenceFeedHostedService> _log;

    public DhanReferenceFeedHostedService(
        DhanReferenceFeed dhan,
        MockMarketService market,
        ILogger<DhanReferenceFeedHostedService> log,
        DhanMarketDataWebSocketHealth? wsHealth = null)
    {
        _dhan = dhan;
        _market = market;
        _log = log;
        _wsHealth = wsHealth;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            if (!_dhan.UseForIndexLtp && !_dhan.UseForEquityLtp)
            {
                await Task.Delay(TimeSpan.FromSeconds(15), stoppingToken);
                continue;
            }

            try
            {
                var boardEquities = _market.GetBoardEquitySymbolsForDhanPoll();
                var fnoSymbols = CollectWatchedFnoTradingSymbols();
                await _dhan.RefreshMarketQuotesAsync(boardEquities, fnoSymbols, stoppingToken);
                await _market.ApplyDhanReferenceQuotesAsync(_dhan.CachedQuotesSnapshot(), stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _log.LogDebug(ex, "Dhan reference quote poll failed.");
            }

            var wsHealthy = _wsHealth?.IsHealthy(TimeSpan.FromSeconds(12)) == true;
            var delay = NseCashSession.IsLiveIntradayWindowNow()
                ? wsHealthy ? TimeSpan.FromSeconds(8) : TimeSpan.FromMilliseconds(1100)
                : TimeSpan.FromSeconds(5);
            await Task.Delay(delay, stoppingToken);
        }
    }

    private static List<string> CollectWatchedFnoTradingSymbols()
    {
        var list = new List<string>();
        foreach (var (chartName, _) in ChartLiveStreamService.WatchedCharts())
        {
            if (!OptionChartLabelParser.LooksLikeOptionChartName(chartName)
                || !OptionChartLabelParser.TryParse(chartName, out var spec))
            {
                continue;
            }

            foreach (var key in OptionSymbols.QuoteKeys(spec.Underlying, spec.Expiry, spec.Strike, spec.Side))
            {
                var sym = key.Contains(':') ? key[(key.IndexOf(':') + 1)..] : key;
                list.Add(sym);
            }
        }

        return list.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }
}