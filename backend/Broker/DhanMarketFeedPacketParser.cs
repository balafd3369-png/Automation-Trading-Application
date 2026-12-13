using System.Buffers.Binary;

namespace TradeWithBeast.Broker;

/// <summary>Parses DhanHQ v2 live feed binary packets (little-endian). See live-market-feed docs.</summary>
public static class DhanMarketFeedPacketParser
{
    public const byte ResponseTicker = 2;
    public const byte ResponseQuote = 4;

    public static IReadOnlyList<DhanWebSocketTick> ParseMessage(ReadOnlySpan<byte> buffer)
    {
        if (buffer.Length < 8)
        {
            return [];
        }

        var list = new List<DhanWebSocketTick>();
        var offset = 0;
        while (offset + 8 <= buffer.Length)
        {
            var code = buffer[offset];
            var packetLen = BinaryPrimitives.ReadInt16LittleEndian(buffer.Slice(offset + 1, 2));
            if (packetLen < 8)
            {
                break;
            }

            var total = Math.Min(packetLen, buffer.Length - offset);
            if (total < 8)
            {
                break;
            }

            var segment = buffer[offset + 3];
            var securityId = BinaryPrimitives.ReadInt32LittleEndian(buffer.Slice(offset + 4, 4));
            var payload = buffer.Slice(offset, total);

            if (code == ResponseTicker && total >= 17)
            {
                var last = ReadFloat32(payload, 8);
                var ltt = BinaryPrimitives.ReadInt32LittleEndian(payload.Slice(12, 4));
                if (last > 0)
                {
                    list.Add(new DhanWebSocketTick(
                        securityId,
                        segment,
                        last,
                        0,
                        0,
                        0,
                        UnixSecondsToUtc(ltt)));
                }
            }
            else if (code == ResponseQuote && total >= 51)
            {
                var last = ReadFloat32(payload, 8);
                var ltt = BinaryPrimitives.ReadInt32LittleEndian(payload.Slice(14, 4));
                var dayOpen = ReadFloat32(payload, 34);
                var dayHigh = ReadFloat32(payload, 42);
                var dayLow = ReadFloat32(payload, 46);
                if (last > 0)
                {
                    list.Add(new DhanWebSocketTick(
                        securityId,
                        segment,
                        last,
                        dayOpen,
                        dayHigh,
                        dayLow,
                        UnixSecondsToUtc(ltt)));
                }
            }

            offset += total;
        }

        return list;
    }

    private static decimal ReadFloat32(ReadOnlySpan<byte> packet, int start)
    {
        var bits = BinaryPrimitives.ReadInt32LittleEndian(packet.Slice(start, 4));
        return (decimal)BitConverter.Int32BitsToSingle(bits);
    }

    private static DateTimeOffset? UnixSecondsToUtc(int epochSeconds)
    {
        if (epochSeconds <= 0)
        {
            return null;
        }

        return DateTimeOffset.FromUnixTimeSeconds(epochSeconds);
    }
}