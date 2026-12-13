using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;
using TradeWithBeast.Configuration;

namespace TradeWithBeast.RateLimiting;

public static class RateLimitingServiceExtensions
{
    public static void AddTradeWithBeastRateLimiting(this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        services.Configure<RateLimitOptions>(configuration.GetSection(RateLimitOptions.Section));
        services.PostConfigure<RateLimitOptions>(options =>
        {
            var sectionEnabled = configuration.GetValue<bool?>($"{RateLimitOptions.Section}:Enabled");
            options.Enabled = sectionEnabled ?? !(environment.IsDevelopment() || environment.IsEnvironment("Testing"));
        });

        services.AddRateLimiter(rateLimiterOptions =>
        {
            rateLimiterOptions.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            rateLimiterOptions.OnRejected = async (context, cancellationToken) =>
            {
                if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
                {
                    context.HttpContext.Response.Headers.RetryAfter = ((int)retryAfter.TotalSeconds).ToString();
                }

                await context.HttpContext.Response.WriteAsJsonAsync(
                    new { message = "Too many requests. Please try again later." },
                    cancellationToken);
            };

            rateLimiterOptions.AddPolicy(RateLimitPolicyNames.Auth, context => ResolveAuthPartition(context));
            rateLimiterOptions.AddPolicy(RateLimitPolicyNames.Api, context => ResolveApiPartition(context));
            rateLimiterOptions.AddPolicy(RateLimitPolicyNames.SignalR, context => ResolveSignalRPartition(context));
        });

        return;

        RateLimitPartition<string> ResolveAuthPartition(HttpContext context) =>
            ResolvePartition(context, o => CreateFixedWindowPartition(context, o.AuthPermitLimit, o.AuthWindowSeconds, "auth"));

        RateLimitPartition<string> ResolveApiPartition(HttpContext context) =>
            ResolvePartition(context, o => CreateFixedWindowPartition(context, o.ApiPermitLimit, o.ApiWindowSeconds, "api"));

        RateLimitPartition<string> ResolveSignalRPartition(HttpContext context) =>
            ResolvePartition(context, o => CreateFixedWindowPartition(context, o.SignalRPermitLimit, o.SignalRWindowSeconds, "signalr"));

        RateLimitPartition<string> ResolvePartition(HttpContext context, Func<RateLimitOptions, RateLimitPartition<string>> factory)
        {
            var options = context.RequestServices.GetRequiredService<IOptionsMonitor<RateLimitOptions>>().CurrentValue;
            if (!options.Enabled)
            {
                return RateLimitPartition.GetNoLimiter("disabled");
            }

            return factory(options);
        }
    }

    private static RateLimitPartition<string> CreateFixedWindowPartition(
        HttpContext context,
        int permitLimit,
        int windowSeconds,
        string suffix)
    {
        // Logged-in users get their own bucket so testers behind one NAT / office IP don't share a limit.
        var userId = context.Items["UserId"]?.ToString();
        var client = !string.IsNullOrWhiteSpace(userId)
            ? $"user:{userId}"
            : $"ip:{context.Connection.RemoteIpAddress?.ToString() ?? "unknown"}";
        var partitionKey = $"{client}:{suffix}";
        return RateLimitPartition.GetFixedWindowLimiter(partitionKey, _ => new FixedWindowRateLimiterOptions
        {
            AutoReplenishment = true,
            PermitLimit = Math.Max(1, permitLimit),
            Window = TimeSpan.FromSeconds(Math.Max(1, windowSeconds)),
            QueueLimit = 0,
        });
    }
}