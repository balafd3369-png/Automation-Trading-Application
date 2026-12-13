using System.Net;
using System.Net.Http.Json;
using TradeWithBeast.Models;
using TradeWithBeast.Services;

namespace TradeWithBeast.Tests.Integration;

public sealed class PaperAgentApiTests : IClassFixture<TestWebApplicationFactory>
{
    private readonly HttpClient _client;

    public PaperAgentApiTests(TestWebApplicationFactory factory)
    {
        _client = factory.CreateClient();
    }

    [Fact]
    public async Task Snapshot_starts_stopped_with_ten_lakh_allocation()
    {
        await using var factory = new TestWebApplicationFactory();
        using var client = factory.CreateClient();
        var snapshot = await client.GetFromJsonAsync<PaperAgentSnapshot>("/api/paper-agent");

        Assert.NotNull(snapshot);
        Assert.True(snapshot!.PaperMode);
        Assert.Equal(1_000_000m, snapshot.Config!.AllocatedCapital);
    }

    [Fact]
    public async Task Confirm_without_pending_trade_does_not_execute()
    {
        var token = await TestAuthHelper.LoginAdminAsync(_client, "admin@test.local", TestAuthHelper.DefaultAdminPassword);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/paper-agent/command");
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
        request.Content = JsonContent.Create(new PaperAgentCommandRequest("confirm"));
        var response = await _client.SendAsync(request);
        var snapshot = await response.Content.ReadFromJsonAsync<PaperAgentSnapshot>();

        Assert.NotNull(snapshot);
        Assert.Null(snapshot!.PendingTrade);
        Assert.Empty(snapshot.Positions);
        Assert.Contains("no pending trade", snapshot.Messages[^1].Text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Configuration_starts_scanning_but_does_not_open_unapproved_trade()
    {
        var token = await TestAuthHelper.LoginAdminAsync(_client, "admin@test.local", TestAuthHelper.DefaultAdminPassword);
        async Task<HttpResponseMessage> PostCommandAsync(string message)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/api/paper-agent/command");
            request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
            request.Content = JsonContent.Create(new PaperAgentCommandRequest(message));
            return await _client.SendAsync(request);
        }

        var response = await PostCommandAsync("use 1 lakh, target 5000, max loss 1500");
        var snapshot = await response.Content.ReadFromJsonAsync<PaperAgentSnapshot>();

        Assert.NotNull(snapshot);
        Assert.True(snapshot!.Running);
        Assert.Empty(snapshot.Positions);
        Assert.Null(snapshot.PendingTrade);

    }

    [Fact]
    public async Task History_returns_local_user_and_requested_range()
    {
        var history = await _client.GetFromJsonAsync<TradeHistoryResponse>(
            "/api/paper-agent/history?range=3m");

        Assert.NotNull(history);
        Assert.Equal("local-user", history!.UserId);
        Assert.Equal("3m", history.Range);
    }

    [Theory]
    [InlineData("/api/paper-agent/decisions")]
    [InlineData("/api/paper-agent/market-context")]
    [InlineData("/api/paper-agent/positions")]
    [InlineData("/api/paper-agent/events")]
    [InlineData("/api/paper-agent/performance")]
    [InlineData("/api/paper-agent/trades?range=1m")]
    public async Task Extended_paper_agent_contracts_are_available(string path)
    {
        using var response = await _client.GetAsync(path);

        response.EnsureSuccessStatusCode();
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task Live_execution_is_default_off_and_cannot_be_armed()
    {
        using var anonymous = await _client.GetAsync("/api/live-agent");
        Assert.Contains(anonymous.StatusCode, new[] { HttpStatusCode.Unauthorized, HttpStatusCode.Forbidden });

        var token = await TestAuthHelper.LoginAdminAsync(_client, "admin@test.local", TestAuthHelper.DefaultAdminPassword);
        using var get = new HttpRequestMessage(HttpMethod.Get, "/api/live-agent");
        get.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
        using var getResponse = await _client.SendAsync(get);
        var snapshot = await getResponse.Content.ReadFromJsonAsync<LiveExecutionSnapshot>();
        Assert.NotNull(snapshot);
        Assert.False(snapshot!.FeatureEnabled);
        Assert.False(snapshot.Armed);

        using var arm = new HttpRequestMessage(HttpMethod.Post, "/api/live-agent/arm");
        arm.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
        arm.Content = JsonContent.Create(new ArmLiveRequest(LiveExecutionCoordinator.ArmAcknowledgement));
        using var response = await _client.SendAsync(arm);
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Paper_strategy_switches_default_on_and_admin_can_toggle()
    {
        var initial = await _client.GetFromJsonAsync<List<PaperStrategySwitch>>("/api/paper-agent/strategy-switches");
        Assert.NotNull(initial);
        Assert.Equal(PaperStrategySwitchStore.Strategies.Count, initial!.Count);
        Assert.Contains(initial, s => s.StrategyCode == ZoneBoardPattern.S2BounceLong);

        using var anonymous = await _client.PostAsJsonAsync(
            "/api/paper-agent/strategy-switches",
            new PaperStrategySwitchRequest { StrategyCode = ZoneBoardPattern.S2BounceLong, Enabled = false });
        Assert.Contains(anonymous.StatusCode, new[] { HttpStatusCode.Unauthorized, HttpStatusCode.Forbidden });

        var token = await TestAuthHelper.LoginAdminAsync(_client, "admin@test.local", TestAuthHelper.DefaultAdminPassword);
        async Task<HttpResponseMessage> SetAsync(string code, bool enabled)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/api/paper-agent/strategy-switches");
            request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
            request.Content = JsonContent.Create(new PaperStrategySwitchRequest { StrategyCode = code, Enabled = enabled });
            return await _client.SendAsync(request);
        }

        using (var off = await SetAsync(ZoneBoardPattern.S2BounceLong, false))
        {
            Assert.Equal(HttpStatusCode.OK, off.StatusCode);
        }

        var afterOff = await _client.GetFromJsonAsync<List<PaperStrategySwitch>>("/api/paper-agent/strategy-switches");
        Assert.False(afterOff!.Single(s => s.StrategyCode == ZoneBoardPattern.S2BounceLong).Enabled);
        Assert.True(afterOff.Single(s => s.StrategyCode == ZoneBoardPattern.B1BreakLong).Enabled);

        using (var unknown = await SetAsync("NOT_A_STRATEGY", false))
        {
            Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        }

        using (var on = await SetAsync(ZoneBoardPattern.S2BounceLong, true))
        {
            Assert.Equal(HttpStatusCode.OK, on.StatusCode);
        }

        var afterOn = await _client.GetFromJsonAsync<List<PaperStrategySwitch>>("/api/paper-agent/strategy-switches");
        Assert.True(afterOn!.Single(s => s.StrategyCode == ZoneBoardPattern.S2BounceLong).Enabled);
    }
}
