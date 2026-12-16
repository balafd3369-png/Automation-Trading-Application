using TradeWithBeast.Broker;
using TradeWithBeast.Models;

namespace TradeWithBeast.Services;

public sealed class ManualTradingService
{
    private const decimal PriceProtectionPercent = 0.25m;
    private readonly TradeHistoryStore _history;
    private readonly ManualOrderCapitalValidator _capital;
    private readonly MockMarketService _market;
    private readonly PaperTradingAgent _paper;
    private readonly BrokerConnectionManager _brokers;
    private readonly TradingPlatformOptions _platform;
    private readonly LiveExecutionOptions _liveOptions;
    private readonly LiveTradingExecutionSafetyService _safety;
    private readonly BrokerLiveOrderSettlement _settlement;
    private readonly UserDashboardService _dashboard;
    private readonly ICurrentUserAccessor _current;
    private readonly ILogger<ManualTradingService> _log;

    public ManualTradingService(
        TradeHistoryStore history,
        ManualOrderCapitalValidator capital,
        MockMarketService market,
        PaperTradingAgent paper,
        BrokerConnectionManager brokers,
        TradingPlatformOptions platform,
        LiveExecutionOptions liveOptions,
        LiveTradingExecutionSafetyService safety,
        BrokerLiveOrderSettlement settlement,
        UserDashboardService dashboard,
        ICurrentUserAccessor current,
        ILogger<ManualTradingService> log)
    {
        _history = history;
        _capital = capital;
        _market = market;
        _paper = paper;
        _brokers = brokers;
        _platform = platform;
        _liveOptions = liveOptions;
        _safety = safety;
        _settlement = settlement;
        _dashboard = dashboard;
        _current = current;
        _log = log;
    }

    /// <summary>Marks open manual paper legs to market before ledger/history reads.</summary>
    public void RefreshOpenPaperMarks() => RefreshManualPaperMarks();

    public ManualTradingSnapshot GetSnapshot(string executionMode)
    {
        var mode = NormalizeMode(executionMode);
        var now = DateTimeOffset.UtcNow;
        if (mode == "PAPER" && _current.IsAuthenticated)
        {
            _dashboard.SyncManualPaperAccount();
        }

        var capital = mode == "PAPER" ? _capital.BuildPaperSummary() : _capital.BuildLiveSummary();
        RefreshManualPaperMarks();
        var capitalPerTrade = _paper.Snapshot().Config?.AllocatedCapital is > 0
            ? _paper.Snapshot().Config!.AllocatedCapital / 10
            : 100_000m;
        var history = _history.QueryManualPaperTrades(now.AddMonths(-3), now, capitalPerTrade);
        var positions = history
            .Where(t => t.Status == "OPEN")
            .Select(ToManualPosition)
            .ToList();
        var closedHistory = history.Where(t => t.Status != "OPEN").ToList();
        var orders = _history.ListManualOrders(mode, includeTerminal: true);
        var holdings = BuildHoldings(positions, mode);
        return new(mode, capital, orders, positions, holdings, closedHistory, DateTimeOffset.UtcNow);
    }

    public async Task<(bool Success, string Message, ManualOrderSnapshot? Order)> PlaceOrderAsync(
        ManualTradingPlaceOrderRequest request,
        CancellationToken ct)
    {
        var mode = NormalizeMode(request.ExecutionMode);
        var side = NormalizeSide(request.TransactionType);
        var orderType = NormalizeOrderType(request.OrderType);
        var instrument = InstrumentTypeNormalizer.ToApiValue(InstrumentTypeNormalizer.Parse(request.InstrumentType));
        var symbol = request.Symbol.Trim();
        var underlying = string.IsNullOrWhiteSpace(request.Underlying) ? symbol : request.Underlying.Trim();
        if (string.IsNullOrWhiteSpace(symbol) || request.Quantity <= 0)
        {
            return (false, "Symbol and positive quantity are required.", null);
        }

        var quantityCheck = TradingQuantityRules.Validate(
            request.InstrumentType,
            underlying,
            symbol,
            request.Quantity,
            IstDate(request.Expiry));
        if (!quantityCheck.Valid)
        {
            return (false, quantityCheck.Message, null);
        }

        if (instrument == "OPTION" && (request.Strike is not > 0 || string.IsNullOrWhiteSpace(request.OptionRight)))
        {
            return (false, "Option orders need a strike and CE/PE.", null);
        }

        if (instrument == "OPTION")
        {
            var expiryDate = IstDate(request.Expiry)?.ToDateTime(TimeOnly.MinValue)
                ?? IndexUniverse.NextOptionExpiryOnOrAfter(underlying, DateTime.UtcNow.AddHours(5.5).Date);
            request = request with
            {
                OptionRight = NormalizeOptionRight(request.OptionRight!),
                Expiry = new DateTimeOffset(DateTime.SpecifyKind(expiryDate.Date, DateTimeKind.Unspecified), TimeSpan.FromHours(5.5)),
            };
        }

        var reference = await ResolveReferencePriceAsync(request, symbol, underlying, instrument, ct);
        if (reference is null or <= 0)
        {
            return instrument == "OPTION"
                ? (false, $"No live premium for {underlying} {request.Strike:0.##} {request.OptionRight}. Log in to m.Stock so option prices load, then retry.", null)
                : (false, $"No reference price for {symbol}. Open it on the board or connect the broker.", null);
        }

        var fillPrice = ResolveFillPrice(orderType, side, reference.Value, request.LimitPrice);
        if (fillPrice is null)
        {
            return await PlacePendingLimitAsync(request, mode, side, orderType, instrument, symbol, underlying, reference.Value, ct);
        }

        var required = mode == "PAPER"
            ? await PaperRequiredCapitalAsync(request, side, instrument, underlying, fillPrice.Value, orderType, ct)
            : PaperTradeEconomics.CapitalDeployed(request.Quantity, fillPrice.Value);
        var capitalCheck = mode == "PAPER"
            ? _capital.ValidatePaper(required)
            : _capital.ValidateLive(required, useMarginEstimate: false);
        if (!capitalCheck.Allowed)
        {
            return (false, capitalCheck.Message, null);
        }

        if (mode == "PAPER")
        {
            return PlacePaperFill(request, side, instrument, symbol, underlying, fillPrice.Value, required);
        }

        return await PlaceLiveOrderAsync(request, side, orderType, instrument, symbol, underlying, fillPrice.Value, ct);
    }

    public (bool Success, string Message) CancelOrder(string orderId)
    {
        var order = _history.GetManualOrder(orderId);
        if (order is null)
        {
            return (false, "Order not found.");
        }

        if (order.Status is "COMPLETE" or "CANCELLED" or "REJECTED")
        {
            return (false, $"Order is already {order.Status}.");
        }

        var now = DateTimeOffset.UtcNow;
        _history.UpsertManualOrder(order with { Status = "CANCELLED", Message = "Cancelled by user.", UpdatedAt = now });
        return (true, "Order cancelled.");
    }

    public async Task<(bool Success, string Message)> ClosePositionAsync(
        ManualTradingClosePositionRequest request,
        CancellationToken ct)
    {
        var mode = NormalizeMode(request.ExecutionMode);
        var trade = _history.GetManualPaperTrade(request.TradeId);
        if (trade is null || trade.Status != "OPEN")
        {
            return (false, "Manual paper position not found or already closed.");
        }

        if (mode != "PAPER")
        {
            return (false, "Live manual position exit uses broker positions — close from the live book or place a sell order.");
        }

        RefreshManualPaperMarks();
        trade = _history.GetManualPaperTrade(request.TradeId)!;
        var leg = trade.Legs.FirstOrDefault();
        if (leg is null)
        {
            return (false, "Position has no legs.");
        }

        var qty = request.Quantity ?? leg.Quantity;
        if (qty <= 0 || qty > leg.Quantity)
        {
            return (false, "Invalid close quantity.");
        }

        var exitPrice = leg.CurrentPrice ?? leg.EntryPrice ?? leg.ProposedPrice;
        var pnl = PaperTradeEconomics.RealizedPnl(trade.Direction, leg.EntryPrice ?? leg.ProposedPrice, exitPrice, qty);
        var legs = new List<PaperPositionLegSnapshot>
        {
            new(leg.Id, leg.Symbol, leg.Side, qty, leg.EntryPrice ?? leg.ProposedPrice, exitPrice, pnl, leg.Strike, leg.OptionRight, leg.Expiry),
        };
        _history.CloseMultiLegAtomic(trade.Id, legs, "manual close", pnl, DateTimeOffset.UtcNow);
        return (true, $"Closed {qty} @ ₹{exitPrice:N2} (P&L ₹{pnl:N2}).");
    }

    private (bool Success, string Message, ManualOrderSnapshot? Order) PlacePaperFill(
        ManualTradingPlaceOrderRequest request,
        string side,
        string instrument,
        string symbol,
        string underlying,
        decimal fillPrice,
        decimal required)
    {
        var tradeId = Guid.NewGuid().ToString("N");
        var legId = $"{tradeId}-leg-1";
        var direction = side == "BUY" ? "LONG" : "SHORT";
        var proposal = new PaperTradeProposal(
            tradeId,
            instrument,
            symbol,
            direction,
            request.Quantity,
            fillPrice,
            0,
            0,
            "Manual paper order",
            DateTimeOffset.UtcNow.AddHours(8),
            TradeHistoryStore.ManualStrategyId,
            underlying,
            CapitalRequired: required,
            Legs:
            [
                new PaperTradeLegProposal(legId, symbol, underlying, instrument, side, 1, request.Quantity, fillPrice,
                    request.Strike, request.OptionRight, request.Expiry),
            ]);
        var legs = new List<PaperPositionLegSnapshot>
        {
            new(legId, symbol, side, request.Quantity, fillPrice, fillPrice, 0, request.Strike, request.OptionRight, request.Expiry),
        };
        var now = DateTimeOffset.UtcNow;
        _history.SaveManualPaperTradeOpen(proposal, legs, now);
        var order = new ManualOrderSnapshot(
            Guid.NewGuid().ToString("N"),
            "PAPER",
            TradeSourceWire.Manual,
            "COMPLETE",
            symbol,
            underlying,
            instrument,
            side,
            NormalizeOrderType(request.OrderType),
            request.Product,
            ResolveExchange(instrument, underlying),
            request.Quantity,
            request.LimitPrice,
            request.Quantity,
            fillPrice,
            null,
            tradeId,
            "Paper fill simulated.",
            now,
            now);
        _history.UpsertManualOrder(order);
        return (true, $"Paper {side} {request.Quantity} {symbol} @ ₹{fillPrice:N2}.", order);
    }

    private async Task<(bool Success, string Message, ManualOrderSnapshot? Order)> PlacePendingLimitAsync(
        ManualTradingPlaceOrderRequest request,
        string mode,
        string side,
        string orderType,
        string instrument,
        string symbol,
        string underlying,
        decimal reference,
        CancellationToken ct)
    {
        if (orderType != "LIMIT" || request.LimitPrice is not > 0)
        {
            return (false, "Limit price is required for unfilled limit orders.", null);
        }

        var required = mode == "PAPER"
            ? await PaperRequiredCapitalAsync(request, side, instrument, underlying, request.LimitPrice.Value, orderType, ct)
            : PaperTradeEconomics.CapitalDeployed(request.Quantity, request.LimitPrice.Value);
        var capitalCheck = mode == "PAPER"
            ? _capital.ValidatePaper(required)
            : _capital.ValidateLive(required, useMarginEstimate: false);
        if (!capitalCheck.Allowed)
        {
            return (false, capitalCheck.Message, null);
        }

        var now = DateTimeOffset.UtcNow;
        var order = new ManualOrderSnapshot(
            Guid.NewGuid().ToString("N"),
            mode,
            TradeSourceWire.Manual,
            "PENDING",
            symbol,
            underlying,
            instrument,
            side,
            orderType,
            request.Product,
            ResolveExchange(instrument, underlying),
            request.Quantity,
            request.LimitPrice,
            0,
            0,
            null,
            null,
            $"Waiting for market (ref ₹{reference:N2}, limit ₹{request.LimitPrice:N2}).",
            now,
            now);
        _history.UpsertManualOrder(order);
        await Task.CompletedTask;
        return (true, "Limit order queued (paper). It will fill when price is reachable on refresh.", order);
    }

    private async Task<(bool Success, string Message, ManualOrderSnapshot? Order)> PlaceLiveOrderAsync(
        ManualTradingPlaceOrderRequest request,
        string side,
        string orderType,
        string instrument,
        string symbol,
        string underlying,
        decimal referencePrice,
        CancellationToken ct)
    {
        if (!_liveOptions.Enabled)
        {
            return (false, "Live trading is switched off. Turn it on from the dashboard first.", null);
        }

        if (!_brokers.HasSession)
        {
            return (false, "Connect m.Stock before placing live manual orders.", null);
        }

        var orderId = string.IsNullOrWhiteSpace(request.IdempotencyKey)
            ? Guid.NewGuid().ToString("N")
            : request.IdempotencyKey.Trim();
        if (_history.GetManualOrder(orderId) is { } existing && !IsTerminalManualStatus(existing.Status))
        {
            return (true, "Existing order returned without resubmitting to broker (idempotent).", existing);
        }

        var gate = _safety.AssertPolicy(LiveOrderSafetyPolicy.NewPlacement);
        if (!gate.Allowed)
        {
            return (false, gate.Message, null);
        }

        var proposal = new PaperTradeProposal(
            orderId,
            instrument,
            symbol,
            side == "BUY" ? "LONG" : "SHORT",
            request.Quantity,
            referencePrice,
            0,
            0,
            "Manual live order",
            DateTimeOffset.UtcNow.AddMinutes(30),
            TradeHistoryStore.ManualStrategyId,
            underlying,
            Legs:
            [
                new PaperTradeLegProposal(
                    "leg-1", symbol, underlying, instrument, side, 1, request.Quantity, referencePrice,
                    request.Strike, request.OptionRight, request.Expiry),
            ]);

        if (!InstrumentExecutionPolicy.LiveBrokerRoutingAllowed(proposal, _platform.FuturesEnabled))
        {
            return (false, InstrumentExecutionPolicy.FuturesDisabledLiveMessage, null);
        }

        if (side == "SELL" && instrument == "OPTION")
        {
            var marginOrder = BuildBrokerOrder(proposal.Id, proposal.Legs![0], request.Product, referencePrice, orderType, request.LimitPrice);
            var margin = await _brokers.Orders.CalculateMarginAsync(marginOrder, ct);
            if (margin.Success && margin.Data is not null)
            {
                var check = _capital.ValidateLive(margin.Data.TotalMargin, useMarginEstimate: true);
                if (!check.Allowed)
                {
                    return (false, check.Message, null);
                }
            }
        }

        var brokerRequest = BuildBrokerOrder(proposal.Id, proposal.Legs![0], request.Product, referencePrice, orderType, request.LimitPrice);
        var placed = await _brokers.Orders.PlaceOrderAsync(brokerRequest, ct);
        var now = DateTimeOffset.UtcNow;
        if (!placed.Success || string.IsNullOrWhiteSpace(placed.Data))
        {
            return (false, placed.Message, null);
        }

        _history.SaveManualLiveTrade(proposal, request.Product);
        var submitted = new ManualOrderSnapshot(
            orderId,
            "LIVE",
            TradeSourceWire.Manual,
            "SUBMITTED",
            symbol,
            underlying,
            instrument,
            side,
            orderType,
            request.Product,
            brokerRequest.Exchange,
            request.Quantity,
            request.LimitPrice,
            0,
            0,
            placed.Data,
            proposal.Id,
            placed.Message,
            now,
            now);
        _history.UpsertManualOrder(submitted);

        var terminal = await _settlement.WaitForTerminalAsync(_brokers.Orders, placed.Data, request.Quantity, ct);
        var finalStatus = BrokerLiveOrderSettlement.NormalizeStatus(terminal.Status);
        if (terminal.Status is "UNKNOWN" or "TIMEOUT")
        {
            finalStatus = terminal.Status;
        }

        var order = submitted with
        {
            Status = finalStatus,
            FilledQuantity = terminal.FilledQuantity,
            AveragePrice = terminal.FilledQuantity > 0 ? referencePrice : 0,
            Message = terminal.Message,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        _history.UpsertManualOrder(order);
        _log.LogInformation("Manual live order {OrderId} broker={BrokerId} status={Status}", order.Id, placed.Data, order.Status);
        var successMessage = finalStatus is "UNKNOWN" or "TIMEOUT"
            ? "Order submitted; broker status uncertain — investigate before resubmitting."
            : $"Live order status: {finalStatus}.";
        return (finalStatus is not ("UNKNOWN" or "TIMEOUT"), successMessage, order);
    }

    private static bool IsTerminalManualStatus(string status) =>
        status is "COMPLETE" or "COMPLETED" or "FILLED" or "REJECTED" or "CANCELLED" or "CANCELED";

    private BrokerOrderRequest BuildBrokerOrder(
        string tradeId,
        PaperTradeLegProposal leg,
        string product,
        decimal referencePrice,
        string orderType,
        decimal? limitPrice)
    {
        var protection = PriceProtectionPercent / 100m;
        decimal price;
        if (orderType == "LIMIT" && limitPrice is > 0)
        {
            price = limitPrice.Value;
        }
        else
        {
            var raw = leg.Side == "BUY"
                ? referencePrice * (1m + protection)
                : referencePrice * (1m - protection);
            price = Math.Max(0.05m, decimal.Round(raw / 0.05m, 0, MidpointRounding.AwayFromZero) * 0.05m);
        }

        var exchange = ResolveExchange(leg.InstrumentType, leg.Underlying);
        var tag = $"TWB-MAN-{tradeId[..Math.Min(6, tradeId.Length)]}";
        return new(
            exchange,
            leg.Symbol,
            leg.Side,
            leg.Quantity,
            product,
            orderType == "LIMIT" && limitPrice is > 0 ? "LIMIT" : "LIMIT",
            price,
            0,
            "DAY",
            "regular",
            tag,
            leg.Underlying,
            leg.Expiry?.UtcDateTime,
            leg.Strike,
            leg.OptionRight,
            leg.InstrumentType);
    }

    private void RefreshManualPaperMarks()
    {
        var board = _market.Snapshot();
        var now = DateTimeOffset.UtcNow;
        var capitalPerTrade = _paper.Snapshot().Config?.AllocatedCapital is > 0
            ? _paper.Snapshot().Config!.AllocatedCapital / 10
            : 100_000m;
        var open = _history.QueryManualPaperTrades(now.AddMonths(-3), now, capitalPerTrade)
            .Where(t => t.Status == "OPEN")
            .ToList();
        foreach (var trade in open)
        {
            var legs = trade.Legs.Select(leg =>
            {
                leg = EnsureLegOptionMetadata(trade.Id, leg);
                var mark = leg.InstrumentType.Equals("OPTION", StringComparison.OrdinalIgnoreCase)
                    ? OptionMark(trade.Underlying, leg) ?? leg.CurrentPrice ?? leg.ProposedPrice
                    : ResolveBoardLast(board, leg.Symbol, trade.Underlying, leg.CurrentPrice ?? leg.ProposedPrice);
                var entry = leg.EntryPrice ?? leg.ProposedPrice;
                var legPnl = PaperTradeEconomics.LegPnl(leg with { CurrentPrice = mark });
                return new PaperPositionLegSnapshot(
                    leg.Id, leg.Symbol, leg.Side, leg.Quantity, entry, mark, legPnl,
                    leg.Strike, leg.OptionRight, leg.Expiry);
            }).ToList();
            _history.UpdateLegMarks(trade.Id, legs);
        }

    }

    private async Task<decimal?> ResolveReferencePriceAsync(
        ManualTradingPlaceOrderRequest request,
        string symbol,
        string underlying,
        string instrument,
        CancellationToken ct)
    {
        if (instrument == "OPTION")
        {
            return await ResolveOptionPremiumAsync(underlying, request.Strike!.Value, request.OptionRight!, request.Expiry, ct);
        }

        return await ResolveBoardPriceAsync(symbol, underlying, ct);
    }

    private async Task<decimal?> ResolveOptionPremiumAsync(
        string underlying,
        decimal strike,
        string optionRight,
        DateTimeOffset? expiry,
        CancellationToken ct)
    {
        var side = NormalizeOptionRight(optionRight);
        var expiryDate = IstDate(expiry)?.ToDateTime(TimeOnly.MinValue)
            ?? IndexUniverse.NextOptionExpiryOnOrAfter(underlying, DateTime.UtcNow.AddHours(5.5).Date);
        try
        {
            var chain = await _market.OptionChainAsync(underlying, expiryDate, ct);
            var hit = chain.FirstOrDefault(q => q.Strike == strike && q.Side.Equals(side, StringComparison.OrdinalIgnoreCase));
            var fromChain = hit is null ? 0m : hit.Last > 0 ? hit.Last : hit.PreviousClose;
            if (fromChain > 0)
            {
                return fromChain;
            }

            if (_brokers.HasSession)
            {
                var quote = await _brokers.Market.GetOptionQuoteAsync(underlying, expiryDate, strike, side, ct);
                var fromQuote = quote is null ? 0m : quote.Last > 0 ? quote.Last : quote.Close;
                if (fromQuote > 0)
                {
                    return fromQuote;
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.LogWarning(ex, "Option premium lookup failed for {Underlying} {Strike} {Side}", underlying, strike, side);
        }

        return null;
    }

    /// <summary>
    /// Paper capital the broker would block: premium for long options and stock, margin for futures and
    /// short options (broker calculator when logged in, else a configured % of contract value).
    /// </summary>
    private async Task<decimal> PaperRequiredCapitalAsync(
        ManualTradingPlaceOrderRequest request,
        string side,
        string instrument,
        string underlying,
        decimal price,
        string orderType,
        CancellationToken ct)
    {
        var premiumOrValue = PaperTradeEconomics.CapitalDeployed(request.Quantity, price);
        var needsMargin = instrument == "FUTURE" || (instrument == "OPTION" && side == "SELL");
        if (!needsMargin)
        {
            return premiumOrValue;
        }

        if (_brokers.HasSession)
        {
            try
            {
                var leg = new PaperTradeLegProposal(
                    "leg-1", request.Symbol.Trim(), underlying, instrument, side, 1, request.Quantity, price,
                    request.Strike, request.OptionRight, request.Expiry);
                var brokerMargin = await _brokers.Orders.CalculateMarginAsync(
                    BuildBrokerOrder("paper-margin", leg, request.Product, price, orderType, request.LimitPrice), ct);
                if (brokerMargin.Success && brokerMargin.Data is { TotalMargin: > 0 } data)
                {
                    return data.TotalMargin;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _log.LogDebug(ex, "Broker margin estimate failed for paper {Instrument} {Underlying}", instrument, underlying);
            }
        }

        var contractPrice = instrument == "FUTURE" ? price : await ResolveBoardPriceAsync(underlying, underlying, ct) ?? price;
        var percent = InstrumentLotMetadata.IsIndexUnderlying(underlying)
            ? _platform.PaperIndexMarginPercent
            : _platform.PaperStockMarginPercent;
        var margin = decimal.Round(contractPrice * request.Quantity * percent / 100m, 2);
        return instrument == "OPTION" ? Math.Max(margin, premiumOrValue) : margin;
    }

    private static decimal ResolveBoardLast(
        BoardResponse board,
        string symbol,
        string underlying,
        decimal fallback)
    {
        var hit = board.Symbols.FirstOrDefault(s =>
            s.Name.Equals(symbol, StringComparison.OrdinalIgnoreCase)
            || s.Name.Equals(underlying, StringComparison.OrdinalIgnoreCase)
            || (!string.IsNullOrWhiteSpace(underlying)
                && s.Name.StartsWith(underlying, StringComparison.OrdinalIgnoreCase)));
        return hit?.Last is > 0 ? hit.Last : fallback;
    }

    private PaperTradeHistoryLegSnapshot EnsureLegOptionMetadata(string tradeId, PaperTradeHistoryLegSnapshot leg)
    {
        if (!leg.InstrumentType.Equals("OPTION", StringComparison.OrdinalIgnoreCase))
        {
            return leg;
        }

        if (leg.Strike is > 0 && !string.IsNullOrWhiteSpace(leg.OptionRight) && IstDate(leg.Expiry) is not null)
        {
            return leg;
        }

        if (!OptionSymbols.TryParseBrokerQuoteKey(leg.Symbol, out var parsed))
        {
            return leg;
        }

        var expiry = new DateTimeOffset(
            DateTime.SpecifyKind(parsed.Expiry.Date.AddHours(15).AddMinutes(30), DateTimeKind.Unspecified),
            TimeSpan.FromHours(5.5));
        _history.UpdateLegOptionFields(tradeId, leg.Id, parsed.Strike, parsed.Side, expiry);
        return leg with
        {
            Strike = parsed.Strike,
            OptionRight = parsed.Side,
            Expiry = expiry,
        };
    }

    private decimal? OptionMark(string underlying, PaperTradeHistoryLegSnapshot leg)
    {
        var strike = leg.Strike;
        var side = leg.OptionRight;
        DateOnly? expiry = IstDate(leg.Expiry);
        if (strike is not > 0 || string.IsNullOrWhiteSpace(side) || expiry is null)
        {
            if (!OptionSymbols.TryParseBrokerQuoteKey(leg.Symbol, out var parsed))
            {
                return null;
            }

            underlying = string.IsNullOrWhiteSpace(underlying) ? parsed.Underlying : underlying;
            strike = parsed.Strike;
            side = parsed.Side;
            expiry = DateOnly.FromDateTime(parsed.Expiry);
        }

        var expiryDate = expiry.Value.ToDateTime(TimeOnly.MinValue);
        var normalizedSide = NormalizeOptionRight(side!);
        var fromCache = _market.CachedOptionLast(underlying, expiryDate, strike!.Value, normalizedSide);
        if (fromCache is > 0)
        {
            return fromCache;
        }

        try
        {
            var chain = _market.OptionChainAsync(underlying, expiryDate, CancellationToken.None).GetAwaiter().GetResult();
            var hit = chain.FirstOrDefault(q =>
                q.Strike == strike.Value && q.Side.Equals(normalizedSide, StringComparison.OrdinalIgnoreCase));
            if (hit is { Last: > 0 })
            {
                return hit.Last;
            }

            if (hit is { PreviousClose: > 0 })
            {
                return hit.PreviousClose;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.LogDebug(ex, "Option chain mark failed for {Underlying} {Symbol}", underlying, leg.Symbol);
        }

        var board = _market.Snapshot();
        foreach (var key in OptionSymbols.QuoteKeys(underlying, expiryDate, strike.Value, normalizedSide))
        {
            var alias = key.Contains(':') ? key[(key.IndexOf(':') + 1)..] : key;
            var hit = board.Symbols.FirstOrDefault(s =>
                s.Name.Equals(key, StringComparison.OrdinalIgnoreCase)
                || s.Name.Equals(alias, StringComparison.OrdinalIgnoreCase));
            if (hit?.Last is > 0)
            {
                return hit.Last;
            }
        }

        return null;
    }

    private static string NormalizeOptionRight(string right) =>
        right.Trim().ToUpperInvariant() is "PE" or "P" or "PUT" ? "PE" : "CE";

    private static DateOnly? IstDate(DateTimeOffset? value) =>
        value is { } v ? DateOnly.FromDateTime(v.ToOffset(TimeSpan.FromHours(5.5)).DateTime) : null;

    private async Task<decimal?> ResolveBoardPriceAsync(
        string symbol,
        string underlying,
        CancellationToken ct)
    {
        var board = _market.Snapshot();
        var hit = board.Symbols.FirstOrDefault(s =>
            s.Name.Equals(symbol, StringComparison.OrdinalIgnoreCase)
            || s.Name.Equals(underlying, StringComparison.OrdinalIgnoreCase));
        if (hit?.Last is > 0)
        {
            return hit.Last;
        }

        var ensured = await _market.EnsureSymbolAsync(symbol, ct);
        return ensured?.Last is > 0 ? ensured.Last : null;
    }

    private static decimal? ResolveFillPrice(string orderType, string side, decimal reference, decimal? limit)
    {
        if (orderType == "MARKET")
        {
            return reference;
        }

        if (limit is not > 0)
        {
            return null;
        }

        var marketable = side == "BUY" ? reference <= limit : reference >= limit;
        return marketable ? reference : null;
    }

    private static ManualPositionSnapshot ToManualPosition(PaperTradeHistorySnapshot trade)
    {
        var leg = trade.Legs.FirstOrDefault();
        var entry = leg is null ? trade.EntryPrice : PaperTradeEconomics.LegEntryPrice(leg);
        var mark = leg?.CurrentPrice ?? entry;
        var pnl = leg is null ? trade.Pnl ?? 0 : PaperTradeEconomics.LegPnl(leg);
        return new(
            trade.Id,
            trade.TradeSource,
            leg?.Symbol ?? trade.Underlying,
            trade.Underlying,
            leg?.InstrumentType ?? "STOCK",
            trade.Direction,
            trade.Quantity > 0 ? trade.Quantity : leg?.Quantity ?? 0,
            entry,
            mark,
            pnl,
            trade.CapitalRequired,
            "MIS",
            trade.OpenedAt ?? trade.CreatedAt);
    }

    private static IReadOnlyList<ManualHoldingSnapshot> BuildHoldings(
        IReadOnlyList<ManualPositionSnapshot> positions,
        string mode)
    {
        if (mode != "PAPER")
        {
            return [];
        }

        return positions
            .Where(p => p.InstrumentType.Equals("STOCK", StringComparison.OrdinalIgnoreCase) && p.Direction == "LONG")
            .GroupBy(p => p.Symbol, StringComparer.OrdinalIgnoreCase)
            .Select(g =>
            {
                var qty = g.Sum(x => x.Quantity);
                var avg = g.Average(x => x.EntryPrice);
                var last = g.Last().CurrentPrice;
                return new ManualHoldingSnapshot(g.Key, "NSE", qty, avg, last, last * qty, (last - avg) * qty);
            })
            .ToList();
    }

    private static string NormalizeMode(string mode) =>
        mode.Equals("LIVE", StringComparison.OrdinalIgnoreCase) ? "LIVE" : "PAPER";

    private static string NormalizeSide(string side) =>
        side.Equals("SELL", StringComparison.OrdinalIgnoreCase) ? "SELL" : "BUY";

    private static string NormalizeOrderType(string orderType) =>
        orderType.Equals("LIMIT", StringComparison.OrdinalIgnoreCase) ? "LIMIT" : "MARKET";

    private static string ResolveExchange(string instrument, string underlying) =>
        instrument switch
        {
            "OPTION" or "FUTURE" => underlying.Equals("SENSEX", StringComparison.OrdinalIgnoreCase) ? "BFO" : "NFO",
            _ => "NSE",
        };
}
