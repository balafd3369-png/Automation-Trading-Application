namespace TradeWithBeast.Broker;

/// <summary>DhanHQ <c>IDX_I</c> security IDs (see Dhan instrument master / docs).</summary>
public static class DhanIndexMap
{
    public const string Segment = "IDX_I";

    private static readonly Dictionary<string, int> NameToSecurityId = new(StringComparer.OrdinalIgnoreCase)
    {
        ["NIFTY"] = 13,
        ["BANKNIFTY"] = 25,
        ["FINNIFTY"] = 27,
        ["SENSEX"] = 51,
    };

    private static readonly Dictionary<int, string> SecurityIdToName =
        NameToSecurityId.ToDictionary(static kv => kv.Value, static kv => kv.Key);

    public static bool IsSupportedIndex(string boardName) =>
        NameToSecurityId.ContainsKey(boardName.Trim());

    public static bool TryGetSecurityId(string boardName, out int securityId) =>
        NameToSecurityId.TryGetValue(boardName.Trim(), out securityId);

    public static bool TryGetBoardName(int securityId, out string boardName) =>
        SecurityIdToName.TryGetValue(securityId, out boardName!);

    public static IReadOnlyList<int> AllSecurityIds() => [13, 25, 27, 51];

    public static string MapInterval(string twbInterval) =>
        twbInterval switch
        {
            "minute" => "1",
            "5minute" => "5",
            "15minute" => "15",
            "60minute" => "60",
            _ => "5",
        };
}