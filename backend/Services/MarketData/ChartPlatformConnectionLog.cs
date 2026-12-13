using System.Text.RegularExpressions;

namespace TradeWithBeast.Services.MarketData;

internal static partial class ChartPlatformConnectionLog
{
    public static string DescribeRedis(string? connection)
    {
        if (string.IsNullOrWhiteSpace(connection))
        {
            return "(empty)";
        }

        return connection.Trim();
    }

    public static string DescribeTimescale(string? connection)
    {
        if (string.IsNullOrWhiteSpace(connection))
        {
            return "(empty)";
        }

        return PasswordPattern().Replace(connection.Trim(), "Password=***");
    }

    [GeneratedRegex("Password\\s*=\\s*[^;]*", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PasswordPattern();
}