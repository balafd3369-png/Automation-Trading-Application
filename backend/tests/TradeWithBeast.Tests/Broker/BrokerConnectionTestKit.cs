namespace TradeWithBeast.Tests.Broker;

internal static class BrokerConnectionTestKit
{
    public static TradeWithBeast.Broker.BrokerConnectionManager Connect(
        TradeWithBeast.Broker.IBrokerMarketClient market,
        TradeWithBeast.Broker.IBrokerOrderClient orders,
        bool dhanOnly = false) =>
        new(
            new TradeWithBeast.Broker.DhanOptions { Enabled = dhanOnly, ReplaceMStockBroker = dhanOnly },
            market,
            orders);
}