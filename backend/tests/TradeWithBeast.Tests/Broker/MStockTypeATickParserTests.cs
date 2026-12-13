using System.Buffers.Binary;
using TradeWithBeast.Broker;

namespace TradeWithBeast.Tests.Broker;

public sealed class MStockTypeATickParserTests
{
    [Fact]
    public void TryParsePacket_parses_index_packet_layout_big_endian()
    {
        Span<byte> packet = stackalloc byte[MStockTypeATickParser.IndexPacketBytes];
        BinaryPrimitives.WriteInt32BigEndian(packet, 26000);
        BinaryPrimitives.WriteInt32BigEndian(packet[4..], 2_435_050);
        BinaryPrimitives.WriteInt32BigEndian(packet[8..], 2_440_000);
        BinaryPrimitives.WriteInt32BigEndian(packet[12..], 2_430_000);
        BinaryPrimitives.WriteInt32BigEndian(packet[16..], 2_432_000);
        BinaryPrimitives.WriteInt32BigEndian(packet[20..], 2_431_000);

        Assert.True(MStockTypeATickParser.TryParsePacket(packet, out var tick));
        Assert.Equal(26000, tick.InstrumentToken);
        Assert.Equal(24350.50m, tick.Last);
        Assert.Equal(24400m, tick.High);
        Assert.Equal(24300m, tick.Low);
    }

    [Fact]
    public void ParseMessage_parses_typeA_multi_packet_header()
    {
        Span<byte> frame = stackalloc byte[54];
        BinaryPrimitives.WriteInt16BigEndian(frame, 1);
        BinaryPrimitives.WriteInt16BigEndian(frame[2..], 48);
        var packet = frame[4..];
        BinaryPrimitives.WriteInt32BigEndian(packet, 26074);
        BinaryPrimitives.WriteInt32BigEndian(packet[4..], 25_000_00);

        var ticks = MStockTypeATickParser.ParseMessage(frame);
        Assert.Single(ticks);
        Assert.Equal(26074, ticks[0].InstrumentToken);
        Assert.Equal(25000m, ticks[0].Last);
    }

    [Fact]
    public void PriceFromPaise_converts_two_decimal_places()
    {
        Assert.Equal(22500.75m, MStockTypeATickParser.PriceFromPaise(2_250_075));
    }
}