using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using TradeWithBeast.Broker;
using TradeWithBeast.Tests.TestSupport;
using Xunit;

namespace TradeWithBeast.Tests.Integration;

public sealed class RateLimitingAuthApiTests : IClassFixture<RateLimitedAuthWebApplicationFactory>
{
    private readonly HttpClient _client;

    public RateLimitingAuthApiTests(RateLimitedAuthWebApplicationFactory factory) =>
        _client = factory.CreateClient();

    [Fact]
    public async Task Login_returns_429_when_auth_limit_exceeded()
    {
        var body = new { email = IntegrationTestAppConfiguration.AdminEmail, password = TestAuthHelper.DefaultAdminPassword };

        for (var i = 0; i < 3; i++)
        {
            var response = await _client.PostAsJsonAsync("/api/auth/login", body);
            if (i < 2)
            {
                Assert.True(response.StatusCode is HttpStatusCode.OK or HttpStatusCode.BadRequest);
            }
            else
            {
                Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
            }
        }
    }
}

public sealed class RateLimitedAuthWebApplicationFactory : WebApplicationFactory<Program>
{
    private readonly string _historyPath = Path.Combine(
        Path.GetTempPath(),
        "trade-with-beast-rate-limit-tests",
        $"trade-history-{Guid.NewGuid():N}.db");

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        IntegrationTestAppConfiguration.AddIdentityAndDatabase(
            builder,
            _historyPath,
            requireAuthentication: true,
            allowAnonymousLocalUser: false);

        builder.ConfigureAppConfiguration((_, config) =>
        {
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["RateLimiting:Enabled"] = "true",
                ["RateLimiting:AuthPermitLimit"] = "2",
                ["RateLimiting:AuthWindowSeconds"] = "60",
            });
        });

        builder.ConfigureServices(services =>
        {
            services.RemoveAll<MStockSessionStore>();
            var sessionPath = Path.Combine(Path.GetTempPath(), "trade-with-beast-rate-limit-tests", "mstock-session.json");
            services.AddSingleton(_ => new MStockSessionStore(sessionPath));
        });
    }

    protected override IHost CreateHost(IHostBuilder builder)
    {
        var host = base.CreateHost(builder);
        return host.WarmUpIdentityStore();
    }
}