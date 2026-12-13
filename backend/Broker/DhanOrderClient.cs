using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using TradeWithBeast.Services;

namespace TradeWithBeast.Broker;

/// <summary>DhanHQ v2 order routing — replaces m.Stock for live execution when configured.</summary>
public sealed class DhanOrderClient : IBrokerOrderClient
{
    private readonly HttpClient _http;
    private readonly DhanOptions _options;
    private readonly DhanScripMaster _scrip;
    private readonly ILogger<DhanOrderClient> _log;

    public DhanOrderClient(
        IHttpClientFactory httpFactory,
        DhanOptions options,
        DhanScripMaster scrip,
        ILogger<DhanOrderClient> log)
    {
        _options = options;
        _scrip = scrip;
        _log = log;
        _http = httpFactory.CreateClient("dhan");
        var baseUrl = string.IsNullOrWhiteSpace(options.RestBaseUrl)
            ? "https://api.dhan.co/v2"
            : options.RestBaseUrl.TrimEnd('/');
        _http.BaseAddress = new Uri(baseUrl + "/");
    }

    private bool Ready =>
        _options.Enabled
        && _options.ReplaceMStockBroker
        && !string.IsNullOrWhiteSpace(_options.ClientId)
        && !string.IsNullOrWhiteSpace(_options.AccessToken);

    public async Task<BrokerApiResult<string>> PlaceOrderAsync(BrokerOrderRequest order, CancellationToken ct)
    {
        if (!Ready)
        {
            return BrokerApiResult<string>.Fail("Dhan trading is not configured.");
        }

        if (!_scrip.TryResolveOrderInstrument(order.Exchange, order.TradingSymbol, out var securityId, out var segment, out _))
        {
            return BrokerApiResult<string>.Fail(
                $"Unknown instrument for Dhan: {order.Exchange}:{order.TradingSymbol}",
                "instrument");
        }

        var body = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["dhanClientId"] = _options.ClientId.Trim(),
            ["correlationId"] = TruncateTag(order.Tag),
            ["transactionType"] = order.TransactionType.Trim().ToUpperInvariant(),
            ["exchangeSegment"] = segment,
            ["productType"] = DhanOrderMapping.MapProductType(order.Product),
            ["orderType"] = DhanOrderMapping.MapOrderType(order.OrderType),
            ["validity"] = string.IsNullOrWhiteSpace(order.Validity) ? "DAY" : order.Validity.ToUpperInvariant(),
            ["securityId"] = securityId.ToString(CultureInfo.InvariantCulture),
            ["quantity"] = order.Quantity,
            ["price"] = order.OrderType.Equals("MARKET", StringComparison.OrdinalIgnoreCase) ? 0m : order.Price,
            ["triggerPrice"] = order.TriggerPrice,
            ["afterMarketOrder"] = !NseCashSession.IsLiveIntradayWindowNow(),
        };

        if (!NseCashSession.IsLiveIntradayWindowNow())
        {
            body["amoTime"] = "OPEN";
        }

        using var req = new HttpRequestMessage(HttpMethod.Post, "orders");
        ApplyAuth(req);
        req.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
        return await SendForOrderIdAsync(req, ct);
    }

    public Task<BrokerApiResult<string>> ModifyOrderAsync(
        string orderId,
        BrokerOrderRequest order,
        int remainingQuantity,
        CancellationToken ct)
    {
        if (!Ready)
        {
            return Task.FromResult(BrokerApiResult<string>.Fail("Dhan trading is not configured."));
        }

        var body = new Dictionary<string, object?>
        {
            ["dhanClientId"] = _options.ClientId.Trim(),
            ["orderId"] = orderId,
            ["orderType"] = DhanOrderMapping.MapOrderType(order.OrderType),
            ["quantity"] = remainingQuantity,
            ["price"] = order.Price,
            ["triggerPrice"] = order.TriggerPrice,
            ["validity"] = string.IsNullOrWhiteSpace(order.Validity) ? "DAY" : order.Validity.ToUpperInvariant(),
        };

        using var req = new HttpRequestMessage(HttpMethod.Put, "orders/" + Uri.EscapeDataString(orderId));
        ApplyAuth(req);
        req.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
        return SendForOrderIdAsync(req, ct);
    }

    public async Task<BrokerApiResult<string>> CancelOrderAsync(string orderId, CancellationToken ct)
    {
        if (!Ready)
        {
            return BrokerApiResult<string>.Fail("Dhan trading is not configured.");
        }

        using var req = new HttpRequestMessage(HttpMethod.Delete, "orders/" + Uri.EscapeDataString(orderId));
        ApplyAuth(req);
        return await SendForOrderIdAsync(req, ct);
    }

    public async Task<BrokerApiResult<IReadOnlyList<BrokerOrder>>> GetOrdersAsync(CancellationToken ct)
    {
        if (!Ready)
        {
            return BrokerApiResult<IReadOnlyList<BrokerOrder>>.Fail("Dhan trading is not configured.");
        }

        using var req = new HttpRequestMessage(HttpMethod.Get, "orders");
        ApplyAuth(req);
        var root = await SendJsonAsync(req, ct);
        if (root.ValueKind == JsonValueKind.Undefined)
        {
            return BrokerApiResult<IReadOnlyList<BrokerOrder>>.Fail("Dhan orders request failed.");
        }

        var list = ParseOrderList(root);
        return new BrokerApiResult<IReadOnlyList<BrokerOrder>>(true, list, "ok");
    }

    public async Task<BrokerApiResult<IReadOnlyList<BrokerTrade>>> GetTradesAsync(CancellationToken ct)
    {
        if (!Ready)
        {
            return BrokerApiResult<IReadOnlyList<BrokerTrade>>.Fail("Dhan trading is not configured.");
        }

        using var req = new HttpRequestMessage(HttpMethod.Get, "trades");
        ApplyAuth(req);
        var root = await SendJsonAsync(req, ct);
        if (root.ValueKind == JsonValueKind.Undefined)
        {
            return BrokerApiResult<IReadOnlyList<BrokerTrade>>.Fail("Dhan trades request failed.");
        }

        var list = ParseTradeList(root);
        return new BrokerApiResult<IReadOnlyList<BrokerTrade>>(true, list, "ok");
    }

    public async Task<BrokerApiResult<IReadOnlyList<BrokerPosition>>> GetPositionsAsync(CancellationToken ct)
    {
        if (!Ready)
        {
            return BrokerApiResult<IReadOnlyList<BrokerPosition>>.Fail("Dhan trading is not configured.");
        }

        using var req = new HttpRequestMessage(HttpMethod.Get, "positions");
        ApplyAuth(req);
        var root = await SendJsonAsync(req, ct);
        if (root.ValueKind == JsonValueKind.Undefined)
        {
            return BrokerApiResult<IReadOnlyList<BrokerPosition>>.Fail("Dhan positions request failed.");
        }

        var list = ParsePositionList(root);
        return new BrokerApiResult<IReadOnlyList<BrokerPosition>>(true, list, "ok");
    }

    public Task<BrokerApiResult<BrokerMargin>> CalculateMarginAsync(BrokerOrderRequest order, CancellationToken ct) =>
        Task.FromResult(BrokerApiResult<BrokerMargin>.Fail("Dhan margin preview not wired yet."));

    public Task<BrokerApiResult<bool>> ConvertPositionAsync(
        string tradingSymbol,
        string exchange,
        string transactionType,
        int quantity,
        string oldProduct,
        string newProduct,
        CancellationToken ct) =>
        Task.FromResult(BrokerApiResult<bool>.Fail("Dhan position conversion not supported via API wrapper."));

    private async Task<BrokerApiResult<string>> SendForOrderIdAsync(HttpRequestMessage req, CancellationToken ct)
    {
        var root = await SendJsonAsync(req, ct);
        if (root.ValueKind == JsonValueKind.Undefined)
        {
            return BrokerApiResult<string>.Fail("Dhan order request failed.", "", HttpStatusCode.BadGateway);
        }

        if (root.TryGetProperty("orderId", out var idProp))
        {
            var id = idProp.GetString() ?? "";
            return new BrokerApiResult<string>(true, id, "placed");
        }

        if (root.TryGetProperty("data", out var data) && data.TryGetProperty("orderId", out var nested))
        {
            return new BrokerApiResult<string>(true, nested.GetString() ?? "", "placed");
        }

        var message = root.TryGetProperty("remarks", out var remarks) ? remarks.ToString() : root.ToString();
        return BrokerApiResult<string>.Fail(message, "dhan");
    }

    private static List<BrokerOrder> ParseOrderList(JsonElement root)
    {
        var rows = new List<BrokerOrder>();
        var array = root.ValueKind == JsonValueKind.Array
            ? root
            : root.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Array ? data : default;
        if (array.ValueKind != JsonValueKind.Array)
        {
            return rows;
        }

        foreach (var node in array.EnumerateArray())
        {
            rows.Add(new BrokerOrder(
                node.TryGetProperty("orderId", out var oid) ? oid.GetString() ?? "" : "",
                "",
                node.TryGetProperty("exchangeSegment", out var seg) ? MapDhanSegment(seg.GetString()) : "NSE",
                node.TryGetProperty("tradingSymbol", out var sym) ? sym.GetString() ?? "" : "",
                node.TryGetProperty("transactionType", out var side) ? side.GetString() ?? "" : "",
                node.TryGetProperty("productType", out var prod) ? prod.GetString() ?? "" : "",
                node.TryGetProperty("orderType", out var ot) ? ot.GetString() ?? "" : "",
                node.TryGetProperty("orderStatus", out var st) ? st.GetString() ?? "" : "",
                "",
                "",
                node.TryGetProperty("quantity", out var qty) && qty.TryGetInt32(out var q) ? q : 0,
                node.TryGetProperty("filledQty", out var fq) && fq.TryGetInt32(out var f) ? f : 0,
                0,
                0,
                node.TryGetProperty("price", out var px) && px.TryGetDecimal(out var p) ? p : 0,
                0,
                0,
                node.TryGetProperty("correlationId", out var tag) ? tag.GetString() ?? "" : "",
                null));
        }

        return rows;
    }

    private static List<BrokerTrade> ParseTradeList(JsonElement root)
    {
        var rows = new List<BrokerTrade>();
        var array = root.ValueKind == JsonValueKind.Array
            ? root
            : root.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Array ? data : default;
        if (array.ValueKind != JsonValueKind.Array)
        {
            return rows;
        }

        foreach (var node in array.EnumerateArray())
        {
            rows.Add(new BrokerTrade(
                node.TryGetProperty("tradeId", out var tid) ? tid.GetString() ?? "" : "",
                node.TryGetProperty("orderId", out var oid) ? oid.GetString() ?? "" : "",
                node.TryGetProperty("exchangeSegment", out var seg) ? MapDhanSegment(seg.GetString()) : "NSE",
                node.TryGetProperty("tradingSymbol", out var sym) ? sym.GetString() ?? "" : "",
                node.TryGetProperty("transactionType", out var side) ? side.GetString() ?? "" : "",
                node.TryGetProperty("productType", out var prod) ? prod.GetString() ?? "" : "",
                node.TryGetProperty("tradedQuantity", out var qty) && qty.TryGetInt32(out var q) ? q : 0,
                node.TryGetProperty("tradedPrice", out var px) && px.TryGetDecimal(out var p) ? p : 0,
                null));
        }

        return rows;
    }

    private static List<BrokerPosition> ParsePositionList(JsonElement root)
    {
        var rows = new List<BrokerPosition>();
        var array = root.ValueKind == JsonValueKind.Array
            ? root
            : root.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Array ? data : default;
        if (array.ValueKind != JsonValueKind.Array)
        {
            return rows;
        }

        foreach (var node in array.EnumerateArray())
        {
            var qty = node.TryGetProperty("netQty", out var nq) && nq.TryGetInt32(out var n) ? n : 0;
            rows.Add(new BrokerPosition(
                node.TryGetProperty("exchangeSegment", out var seg) ? MapDhanSegment(seg.GetString()) : "NSE",
                node.TryGetProperty("tradingSymbol", out var sym) ? sym.GetString() ?? "" : "",
                node.TryGetProperty("productType", out var prod) ? prod.GetString() ?? "" : "",
                qty,
                0,
                node.TryGetProperty("averagePrice", out var ap) && ap.TryGetDecimal(out var avg) ? avg : 0,
                node.TryGetProperty("lastTradedPrice", out var ltp) && ltp.TryGetDecimal(out var last) ? last : 0,
                node.TryGetProperty("unrealizedProfit", out var pnl) && pnl.TryGetDecimal(out var u) ? u : 0));
        }

        return rows;
    }

    private static string MapDhanSegment(string? segment) =>
        (segment ?? "").Contains("BSE", StringComparison.OrdinalIgnoreCase) ? "BSE" : "NSE";

    private void ApplyAuth(HttpRequestMessage req)
    {
        req.Headers.TryAddWithoutValidation("access-token", _options.AccessToken.Trim());
        req.Headers.TryAddWithoutValidation("client-id", _options.ClientId.Trim());
    }

    private async Task<JsonElement> SendJsonAsync(HttpRequestMessage req, CancellationToken ct)
    {
        try
        {
            using var res = await _http.SendAsync(req, ct);
            var text = await res.Content.ReadAsStringAsync(ct);
            if (!res.IsSuccessStatusCode)
            {
                _log.LogWarning("Dhan order API {Code}: {Body}", (int)res.StatusCode, Truncate(text, 300));
                return default;
            }

            using var doc = JsonDocument.Parse(text);
            return doc.RootElement.Clone();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.LogWarning(ex, "Dhan order API call failed");
            return default;
        }
    }

    private static string TruncateTag(string? tag)
    {
        var t = (tag ?? "").Trim();
        if (t.Length == 0)
        {
            return "twb";
        }

        return t.Length <= 24 ? t : t[..24];
    }

    private static string Truncate(string s, int max) => s.Length <= max ? s : s[..max] + "…";
}