namespace TradeWithBeast.Broker;

public static class BrokerIds
{
    public const string MStock = "mstock";
    public const string Dhan = "dhan";

    public static bool IsKnown(string? id) =>
        string.Equals(id, MStock, StringComparison.OrdinalIgnoreCase)
        || string.Equals(id, Dhan, StringComparison.OrdinalIgnoreCase);
}

public enum BrokerAuthKind
{
    Otp,
    AccessToken,
}

public sealed record BrokerProviderInfo(
    string Id,
    string DisplayName,
    BrokerAuthKind AuthKind,
    IReadOnlyList<string> SupportedExchanges);
