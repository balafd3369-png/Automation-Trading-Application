using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TradeWithBeast.Configuration;

namespace TradeWithBeast.Services.MarketData;

public static class PlatformChartSeedRunner
{
    public static async Task<int> RunAsync(IConfiguration configuration, CancellationToken cancellationToken = default)
    {
        var chart = configuration.GetSection(ChartOptions.SectionName).Get<ChartOptions>() ?? new ChartOptions();
        if (string.IsNullOrWhiteSpace(chart.TimescaleConnection))
        {
            Console.Error.WriteLine("Chart:TimescaleConnection is required. Set env Chart__TimescaleConnection or appsettings.");
            return 1;
        }

        var services = new ServiceCollection();
        services.AddLogging(b => b.AddConsole().SetMinimumLevel(LogLevel.Information));
        services.Configure<ChartOptions>(configuration.GetSection(ChartOptions.SectionName));
        services.AddSingleton<ICandleStore, TimescaleCandleStore>();
        var provider = services.BuildServiceProvider();
        var store = provider.GetRequiredService<ICandleStore>();
        await store.EnsureSchemaAsync(cancellationToken);
        var rows = PlatformChartSeedDefaults.BuildAll();
        await store.UpsertCandlesAsync(rows, cancellationToken);
        Console.WriteLine("Platform chart seed complete: {0} candle rows.", rows.Count);
        return 0;
    }
}