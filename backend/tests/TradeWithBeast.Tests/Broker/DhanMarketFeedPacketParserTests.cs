using System.Buffers.Binary;
using TradeWithBeast.Broker;

namespace TradeWithBeast.Tests.Broker;

public sealed class DhanMarketFeedPacketParserTests
{
    [Fact]
    public void Parses_quote_packet_ltp_and_day_ohlc()
    {
        Span<byte> packet = stackalloc byte[51];
        packet[0] = DhanMarketFeedPacketParser.ResponseQuote;
        BinaryPrimitives.WriteInt16LittleEndian(packet.Slice(1, 2), 51);
        packet[3] = 0;
        BinaryPrimitives.WriteInt32LittleEndian(packet.Slice(4, 4), 25);
        WriteFloat(packet, 8, 64_635.25f);
        BinaryPrimitives.WriteInt32LittleEndian(packet.Slice(14, 4), 1_700_000_000);
        WriteFloat(packet, 34, 64_500f);
        WriteFloat(packet, 42, 64_700f);
        WriteFloat(packet, 46, 64_400f);

        var ticks = DhanMarketFeedPacketParser.ParseMessage(packet);
        Assert.Single(ticks);
        Assert.Equal(25, ticks[0].SecurityId);
        Assert.Equal(64_635.25m, ticks[0].Last);
        Assert.Equal(64_500m, ticks[0].DayOpen);
    }

    private static void WriteFloat(Span<byte> packet, int offset, float value)
    {
        BinaryPrimitives.WriteInt32LittleEndian(packet.Slice(offset, 4), BitConverter.SingleToInt32Bits(value));
    }
}