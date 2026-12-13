namespace TradeWithBeast.Broker;

/// <summary>DhanHQ credentials for index chart/LTP reference (orders stay on m.Stock).</summary>
public sealed class DhanOptions
{
    public const string Section = "Dhan";

    public bool Enabled { get; set; }

    /// <summary>Load NIFTY / BANKNIFTY / FINNIFTY / SENSEX candles from Dhan <c>/charts/*</c>.</summary>
    public bool UseForIndexCharts { get; set; } = true;

    /// <summary>Poll Dhan <c>/marketfeed/ohlc</c> for index LTP and day OHLC.</summary>
    public bool UseForIndexLtp { get; set; } = true;

    /// <summary>Equity chart history via Dhan <c>NSE_EQ</c> (requires scrip master).</summary>
    public bool UseForEquityCharts { get; set; } = true;

    /// <summary>Equity LTP for full board + watched charts (batched; ~1 req/s).</summary>
    public bool UseForEquityLtp { get; set; } = true;

    /// <summary>Option / future charts and LTP from Dhan <c>NSE_FNO</c> (m.Stock not used for display).</summary>
    public bool UseForDerivativesCharts { get; set; } = true;

    public bool UseForDerivativesLtp { get; set; } = true;

    /// <summary>
    /// When true (default), board/chart prices come from Dhan; m.Stock is orders/OTP only (no quote WS / OHLC poll).
    /// </summary>
    public bool PreferDhanForDisplay { get; set; } = true;

    /// <summary>
    /// When <see cref="Enabled"/> is true, use Dhan for market data and order APIs instead of m.Stock (recommended).
    /// </summary>
    public bool ReplaceMStockBroker { get; set; } = true;

    /// <summary>Health window for capability API when not using strict Dhan-only display.</summary>
    public int QuoteStaleSeconds { get; set; } = 8;

    public string ClientId { get; set; } = "";

    public string AccessToken { get; set; } = "";

    public string RestBaseUrl { get; set; } = "https://api.dhan.co/v2";

    public string ScripMasterUrl { get; set; } = "https://images.dhan.co/api-data/api-scrip-master.csv";
}