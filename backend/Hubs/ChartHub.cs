using Microsoft.AspNetCore.SignalR;
using TradeWithBeast.Services;

namespace TradeWithBeast.Hubs;

/// <summary>Platform chart push hub (Day 4) — <c>CandleUpdated</c> after worker preload.</summary>
public sealed class ChartHub : Hub
{
    public const string CandleUpdatedEvent = "CandleUpdated";

    private readonly SignalRServerHealthTracker _health;

    public ChartHub(SignalRServerHealthTracker health) => _health = health;

    public override Task OnConnectedAsync()
    {
        _health.RecordConnected();
        return base.OnConnectedAsync();
    }

    public override Task OnDisconnectedAsync(Exception? exception)
    {
        _health.RecordDisconnected(exception);
        return base.OnDisconnectedAsync(exception);
    }

    public static string GroupKey(string symbol, string interval) =>
        $"platform-chart:{symbol.Trim().ToUpperInvariant()}:{NormalizeInterval(interval)}";

    public Task Subscribe(string symbol, string interval = "5minute") =>
        Groups.AddToGroupAsync(Context.ConnectionId, GroupKey(symbol, interval));

    public Task Unsubscribe(string symbol, string interval = "5minute") =>
        Groups.RemoveFromGroupAsync(Context.ConnectionId, GroupKey(symbol, interval));

    private static string NormalizeInterval(string interval) =>
        interval switch
        {
            "1m" or "minute" => "minute",
            "15m" or "15minute" => "15minute",
            _ => "5minute",
        };
}