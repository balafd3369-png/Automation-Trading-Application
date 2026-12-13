using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using StackExchange.Redis;
using TradeWithBeast.Configuration;

namespace TradeWithBeast.Services.MarketData;

public sealed class ChartRedisConnection
{
    public IConnectionMultiplexer? Multiplexer { get; }

    public ChartRedisConnection(IOptions<ChartOptions> options, ILogger<ChartRedisConnection> log)
    {
        var conn = options.Value.RedisConnection;
        if (string.IsNullOrWhiteSpace(conn))
        {
            Multiplexer = null;
            return;
        }

        try
        {
            var config = ConfigurationOptions.Parse(conn);
            config.AbortOnConnectFail = false;
            Multiplexer = ConnectionMultiplexer.Connect(config);
        }
        catch (Exception ex)
        {
            log.LogWarning(ex, "Redis connection failed");
            Multiplexer = null;
        }
    }
}