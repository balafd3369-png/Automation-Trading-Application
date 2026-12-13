using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using TradeWithBeast.Authorization;
using TradeWithBeast.Controllers;
using TradeWithBeast.Models;
using TradeWithBeast.Services;

namespace TradeWithBeast.Tests.Integration;

public sealed class OperationsAuthorizationApiTests : IClassFixture<AuthRequiredWebApplicationFactory>
{
    private readonly HttpClient _client;

    public OperationsAuthorizationApiTests(AuthRequiredWebApplicationFactory factory) => _client = factory.CreateClient();

    [Fact]
    public async Task Trader_emergency_returns_403()
    {
        var token = await RegisterTraderAsync();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/operations/emergency");
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
        request.Content = JsonContent.Create(new OperationsEmergencyRequest(
            "DISARM_LIVE",
            OperationsSuiteService.EmergencyConfirmPhrase));
        var response = await _client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public void Operations_controller_enforces_admin_authorize_attribute()
    {
        var attribute = typeof(OperationsController).GetCustomAttribute<AdminAuthorizeAttribute>();
        Assert.NotNull(attribute);
    }

    [Fact]
    public async Task Trader_circuit_breaker_reset_returns_403()
    {
        var token = await RegisterTraderAsync();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/operations/circuit-breaker/reset");
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
        request.Content = JsonContent.Create(new OperationsCircuitBreakerResetRequest("test"));
        var response = await _client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    private async Task<string> RegisterTraderAsync()
    {
        var response = await _client.PostAsJsonAsync(
            "/api/auth/register",
            new AuthRegisterRequest($"trader-{Guid.NewGuid():N}@test.local", "password-123", "Trader"));
        response.EnsureSuccessStatusCode();
        var session = await response.Content.ReadFromJsonAsync<AuthSessionResponse>();
        return session!.Token;
    }
}

public sealed class ProductionRegistrationSecurityTests
{
    [Fact]
    public async Task Production_invite_only_rejects_open_registration()
    {
        await using var factory = new ProductionInviteOnlyWebApplicationFactory();
        var client = factory.CreateClient();
        var response = await client.PostAsJsonAsync(
            "/api/auth/register",
            new AuthRegisterRequest($"blocked-{Guid.NewGuid():N}@test.local", "password-123", "Trader"));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("invite-only", body, StringComparison.OrdinalIgnoreCase);
    }

    private sealed class ProductionInviteOnlyWebApplicationFactory : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(Microsoft.AspNetCore.Hosting.IWebHostBuilder builder)
        {
            builder.UseEnvironment("Production");
            builder.UseSetting("TradeHistory:DatabasePath", Path.Combine(
                Path.GetTempPath(),
                $"twb-prod-reg-{Guid.NewGuid():N}.db"));
            builder.UseSetting("SystemIdentity:AdminEmail", "admin@test.local");
            builder.UseSetting("SystemIdentity:AdminPassword", TestAuthHelper.DefaultAdminPassword);
            builder.UseSetting("LiveTrading:Enabled", "false");
            // RegistrationMode inherits InviteOnly from appsettings.Production.json
        }
    }
}
