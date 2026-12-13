namespace TradeWithBeast.Services.MarketData;

public static class PlatformCandleSources
{
    public const string Seed = "seed";
    public const string DemoWorker = "demo-worker";
    public const string MStockWorker = "mstock-worker";
    public const string MStockHistorical = "mstock-historical";
    public const string DhanHistorical = "dhan-historical";

    public static readonly string[] SyntheticSources = [Seed, DemoWorker, "test-ist-upsert"];
}