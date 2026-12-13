using System.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using TradeWithBeast.Models;

namespace TradeWithBeast.Services;

/// <summary>Day 1 — structured chart HTTP audit (logging only; no behavior change).</summary>
public static class ChartRequestAudit
{
    public const string CorrelationHeader = "X-Correlation-Id";

    public static string ResolveRequestId(HttpContext http)
    {
        if (http.Request.Headers.TryGetValue(CorrelationHeader, out var hdr) && !string.IsNullOrWhiteSpace(hdr))
        {
            return hdr.ToString().Trim();
        }

        return http.TraceIdentifier;
    }

    public static void LogGetChart(
        ILogger logger,
        string requestId,
        string symbol,
        string interval,
        string depth,
        int statusCode,
        long durationMs,
        ChartResponse? chart)
    {
        var provider = chart?.ChartSource.ToString() ?? "None";
        var bars = chart?.Candles?.Count ?? 0;
        var status = statusCode >= 200 && statusCode < 300 ? "Success" : statusCode == 404 ? "NotFound" : "Error";

        logger.LogInformation(
            "ChartHttpAudit {RequestId} {Symbol} {Interval} {Depth} {Provider} {DurationMs} {Bars} {StatusCode} {Status}",
            requestId,
            symbol,
            interval,
            depth,
            provider,
            durationMs,
            bars,
            statusCode,
            status);
    }
}