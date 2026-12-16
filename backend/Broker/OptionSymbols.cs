using System.Globalization;
using System.Text.RegularExpressions;

namespace TradeWithBeast.Broker;

using TradeWithBeast.Services;

public static partial class OptionSymbols
{
    public sealed record BrokerOptionContract(string Underlying, DateTime Expiry, decimal Strike, string Side);

    /// <summary>Parses m.Stock/Kite compact keys such as <c>NFO:NIFTY26D2225800CE</c>.</summary>
    public static bool TryParseBrokerQuoteKey(string? quoteKey, out BrokerOptionContract contract)
    {
        contract = null!;
        if (string.IsNullOrWhiteSpace(quoteKey))
        {
            return false;
        }

        var text = quoteKey.Trim();
        var colon = text.IndexOf(':', StringComparison.Ordinal);
        if (colon >= 0)
        {
            text = text[(colon + 1)..];
        }

        var match = BrokerCompactRegex().Match(text);
        if (!match.Success)
        {
            return false;
        }

        var underlying = match.Groups["u"].Value.ToUpperInvariant();
        if (!int.TryParse(match.Groups["yy"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var yy))
        {
            return false;
        }

        if (!int.TryParse(match.Groups["dd"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var day))
        {
            return false;
        }

        if (!decimal.TryParse(match.Groups["strike"].Value, NumberStyles.Number, CultureInfo.InvariantCulture, out var strike))
        {
            return false;
        }

        var side = match.Groups["side"].Value.ToUpperInvariant();
        if (side is not ("CE" or "PE"))
        {
            return false;
        }

        var month = MonthFromCode(match.Groups["mc"].Value);
        if (month is null)
        {
            return false;
        }

        var year = 2000 + yy;
        DateTime expiry;
        try
        {
            expiry = new DateTime(year, month.Value, day);
        }
        catch (ArgumentOutOfRangeException)
        {
            return false;
        }

        contract = new BrokerOptionContract(underlying, expiry, strike, side);
        return true;
    }

    private static int? MonthFromCode(string code) =>
        code switch
        {
            "O" => 10,
            "N" => 11,
            "D" => 12,
            _ when int.TryParse(code, NumberStyles.Integer, CultureInfo.InvariantCulture, out var m) && m is >= 1 and <= 9 => m,
            _ => null,
        };

    [GeneratedRegex(
        @"^(?<u>[A-Z][A-Z&-]+)(?<yy>\d{2})(?<mc>[0-9OND])(?<dd>\d{2})(?<strike>\d+)(?<side>CE|PE)$",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex BrokerCompactRegex();
    public static IReadOnlyList<string> QuoteKeys(string underlying, DateTime expiry, decimal strike, string side)
    {
        var name = underlying.Trim().ToUpperInvariant();
        var right = side.Equals("PE", StringComparison.OrdinalIgnoreCase) ? "PE" : "CE";
        var yy = expiry.Year % 100;
        var monthCode = MonthCode(expiry.Month);
        var dd = expiry.Day.ToString("00", CultureInfo.InvariantCulture);
        var k = decimal.ToInt32(Math.Round(strike, 0, MidpointRounding.AwayFromZero));
        var mon = expiry.ToString("MMM", CultureInfo.InvariantCulture).ToUpperInvariant();
        var exchange = name == "SENSEX" ? "BFO" : "NFO";
        var compact = $"{name}{yy}{monthCode}{dd}{k}{right}";
        var weeklyNamed = $"{name}{yy}{mon}{dd}{k}{right}";
        // The monthly symbol is a different contract for any weekly date; quoting it as a fallback
        // silently showed monthly premiums under a weekly expiry.
        if (!IndexUniverse.IsMonthlyOptionExpiry(name, expiry))
        {
            return [$"{exchange}:{compact}", $"{exchange}:{weeklyNamed}"];
        }

        var monthly = $"{name}{yy}{mon}{k}{right}";
        return
        [
            $"{exchange}:{compact}",
            $"{exchange}:{monthly}",
            $"{exchange}:{weeklyNamed}",
        ];
    }

    public static DateTimeOffset ExpiryIst(string isoDate)
    {
        var day = DateTime.Parse(isoDate, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal).Date;
        var ist = IndiaStandardTime.Zone;
        var local = DateTime.SpecifyKind(day.AddHours(15).AddMinutes(30), DateTimeKind.Unspecified);
        return new DateTimeOffset(local, ist.GetUtcOffset(local));
    }

    /// <summary>m.Stock/Kite weekly code: 1-9 as digit, Oct/Nov/Dec as O/N/D.</summary>
    public static string MonthCode(int month) =>
        month switch
        {
            10 => "O",
            11 => "N",
            12 => "D",
            _ => month.ToString(CultureInfo.InvariantCulture),
        };
}
