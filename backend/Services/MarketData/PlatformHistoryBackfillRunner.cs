using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TradeWithBeast.Broker;
using TradeWithBeast.Configuration;

namespace TradeWithBeast.Services.MarketData;

public static class PlatformHistoryBackfillRunner
{
    public static async Task<int> RunAsync(string[] args, IConfiguration configuration, CancellationToken cancellationToken = default)
    {
        var chart = configuration.GetSection(ChartOptions.SectionName).Get<ChartOptions>() ?? new ChartOptions();
        if (string.IsNullOrWhiteSpace(chart.TimescaleConnection))
        {
            Console.Error.WriteLine("Chart:TimescaleConnection is required.");
            return 1;
        }

        var request = ParseRequest(args);
        var services = new ServiceCollection();
        services.AddLogging(b => b.AddConsole().SetMinimumLevel(LogLevel.Information));
        services.Configure<ChartOptions>(configuration.GetSection(ChartOptions.SectionName));
        var mstock = configuration.GetSection(MStockOptions.Section).Get<MStockOptions>() ?? new MStockOptions();
        var broker = configuration.GetSection(BrokerOptions.Section).Get<BrokerOptions>() ?? new BrokerOptions();
        AppConfigurationBinder.ApplyBrokerOverrides(mstock, broker);
        var infrastructure = configuration.GetSection(InfrastructureOptions.Section).Get<InfrastructureOptions>()
                             ?? new InfrastructureOptions();
        services.AddSingleton(mstock);
        services.AddHttpClient("mstock", client =>
        {
            client.Timeout = TimeSpan.FromSeconds(Math.Clamp(infrastructure.BrokerHttpTimeoutSeconds, 5, 120));
        });
        services.AddSingleton<MStockSessionStore>();
        services.AddSingleton<MStockLoginContext>();
        services.AddSingleton<MStockSessionSignal>();
        services.AddSingleton<MStockAuthClient>();
        services.AddSingleton<IBrokerMarketClient>(sp => sp.GetRequiredService<MStockAuthClient>());
        services.AddSingleton<ChartRedisConnection>();
        services.AddSingleton<ICandleStore, TimescaleCandleStore>();
        services.AddSingleton<RedisChartSeriesCache>();
        services.AddSingleton<NseEquityInstrumentTokenResolver>();
        services.AddSingleton<PlatformHistoryBackfillService>();

        IndexUniverse.RegisterKnownEquityInstrumentTokens();

        var provider = services.BuildServiceProvider();
        var store = provider.GetRequiredService<ICandleStore>();
        await store.EnsureSchemaAsync(cancellationToken);

        var backfill = provider.GetRequiredService<PlatformHistoryBackfillService>();
        var result = await backfill.RunAsync(request, cancellationToken);
        if (!result.Success)
        {
            Console.Error.WriteLine("Platform history backfill failed: {0}", result.Error);
            return 1;
        }

        Console.WriteLine(
            "Platform history backfill OK: {0} {1} fetched={2} upserted={3} syntheticRemoved={4}",
            result.Symbol,
            result.Interval,
            result.Fetched,
            result.Upserted,
            result.SyntheticRemoved);
        return 0;
    }

    public static PlatformHistoryBackfillRequest ParseRequest(string[] args)
    {
        var symbol = "NIFTY";
        var interval = "5minute";
        var days = 30;
        var clearSynthetic = true;

        for (var i = 0; i < args.Length; i++)
        {
            var token = args[i];
            if (token.Equals("--symbol", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            {
                symbol = args[++i];
            }
            else if (token.Equals("--interval", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            {
                interval = args[++i];
            }
            else if (token.Equals("--days", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length
                     && int.TryParse(args[i + 1], out var parsed))
            {
                days = parsed;
                i++;
            }
            else if (token.Equals("--keep-synthetic", StringComparison.OrdinalIgnoreCase))
            {
                clearSynthetic = false;
            }
        }

        return new PlatformHistoryBackfillRequest(symbol, interval, days, clearSynthetic);
    }
}