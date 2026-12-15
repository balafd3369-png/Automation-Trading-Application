using Microsoft.Extensions.Logging;
using TradeWithBeast.Broker;

namespace TradeWithBeast.Services.MarketData;

/// <summary>Resolves NSE EQ m.Stock instrument tokens via OHLC quote (Phase 1B).</summary>
public sealed class NseEquityInstrumentTokenResolver
{
    private readonly IBrokerMarketClient _broker;
    private readonly ILogger<NseEquityInstrumentTokenResolver> _log;
    private readonly EquityInstrumentTokenStore? _store;

    public NseEquityInstrumentTokenResolver(
        IBrokerMarketClient broker,
        ILogger<NseEquityInstrumentTokenResolver> log,
        EquityInstrumentTokenStore? store = null)
    {
        _broker = broker;
        _log = log;
        _store = store;
    }

    public async Task<int> ResolveAsync(string symbol, CancellationToken cancellationToken = default)
    {
        var name = symbol.Trim().ToUpperInvariant();
        if (string.IsNullOrEmpty(name) || IndexUniverse.IsIndex(name))
        {
            return IndexUniverse.DefaultInstrumentToken(name);
        }

        if (IndexUniverse.TryGetEquityInstrumentToken(name, out var cached))
        {
            return cached;
        }

        if (!_broker.HasSession)
        {
            _log.LogWarning("Equity token resolve skipped for {Symbol} — m.Stock session missing", name);
            return 0;
        }

        QuoteSnap? quote;
        try
        {
            quote = await _broker.GetBoardQuoteAsync(name, cancellationToken);
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "m.Stock quote failed while resolving token for {Symbol}", name);
            return 0;
        }

        if (quote is null || quote.InstrumentToken <= 0)
        {
            _log.LogWarning("No instrument_token from m.Stock quote for {Symbol}", name);
            return 0;
        }

        IndexUniverse.RegisterEquityInstrumentToken(name, quote.InstrumentToken);
        try
        {
            _store?.Save(name, quote.InstrumentToken);
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "Could not persist equity instrument token for {Symbol}", name);
        }

        _log.LogInformation("Resolved equity instrument token {Symbol} -> {Token}", name, quote.InstrumentToken);
        return quote.InstrumentToken;
    }

    /// <summary>Phase 1C — resolve tokens for all board equities (m.Stock session required).</summary>
    public async Task<int> ResolveBoardEquitiesAsync(
        IReadOnlyList<string> symbols,
        CancellationToken cancellationToken = default)
    {
        var resolved = 0;
        foreach (var symbol in symbols)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var token = await ResolveAsync(symbol, cancellationToken);
            if (token > 0)
            {
                resolved++;
            }

            await Task.Delay(120, cancellationToken);
        }

        return resolved;
    }
}