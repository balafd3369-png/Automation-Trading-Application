using System.Buffers.Binary;

namespace TradeWithBeast.Broker;

/// <summary>Parses Type A binary tick packets per Mirae m.Stock market-data WebSocket docs (big-endian wire layout).</summary>
public static class MStockTypeATickParser
{
  /// <summary>Legacy equity quote packet size in quote mode.</summary>
  public const int QuotePacketBytes = 200;

  /// <summary>Maximum index quote/full packet size observed on wire.</summary>
  public const int IndexPacketBytes = 48;

  public static IReadOnlyList<MStockWebSocketTick> ParseMessage(ReadOnlySpan<byte> payload)
  {
    if (payload.Length < 2)
    {
      return [];
    }

    var offset = 0;
    var packetCount = BinaryPrimitives.ReadInt16BigEndian(payload);
    offset += 2;
    var list = new List<MStockWebSocketTick>(Math.Max((int)packetCount, 1));

    for (var i = 0; i < packetCount && offset + 2 <= payload.Length; i++)
    {
      var length = BinaryPrimitives.ReadInt16BigEndian(payload[offset..]);
      offset += 2;
      if (length <= 0 || offset + length > payload.Length)
      {
        break;
      }

      var slice = payload.Slice(offset, length);
      if (TryParsePacket(slice, out var tick))
      {
        list.Add(tick);
      }

      offset += length;
    }

    if (list.Count == 0 && payload.Length >= 8)
    {
      if (TryParsePacket(payload, out var single))
      {
        list.Add(single);
      }
      else if (payload.Length > 6 && TryParsePacket(payload[6..], out single))
      {
        list.Add(single);
      }
      else if (payload.Length > 4 && TryParsePacket(payload[4..], out single))
      {
        list.Add(single);
      }
    }

    return list;
  }

  public static bool TryParsePacket(ReadOnlySpan<byte> packet, out MStockWebSocketTick tick)
  {
    tick = null!;
    if (packet.Length < 8)
    {
      return false;
    }

    var token = BinaryPrimitives.ReadInt32BigEndian(packet);
    switch (packet.Length)
    {
      case 8:
        return TryParseLtpPacket(packet, token, out tick);
      case 28:
      case 32:
      case 48:
        if (IsLikelyIndexToken(token))
        {
          return TryParseIndexPacket(packet, token, out tick);
        }

        break;
    }

    if (packet.Length >= IndexPacketBytes
        && IsLikelyIndexToken(token))
    {
      return TryParseIndexPacket(packet, token, out tick);
    }

    if (packet.Length >= 44)
    {
      return TryParseQuotePacket(packet, token, out tick);
    }

    var last = PriceFromBrokerRaw(token, BinaryPrimitives.ReadInt32BigEndian(packet[4..]));
    if (last <= 0)
    {
      return false;
    }

    tick = new MStockWebSocketTick(token, last, 0, 0, 0, 0, ResolveExchange(token), null);
    return true;
  }

  private static bool TryParseLtpPacket(ReadOnlySpan<byte> packet, int token, out MStockWebSocketTick tick)
  {
    tick = null!;
    var last = PriceFromBrokerRaw(token, BinaryPrimitives.ReadInt32BigEndian(packet[4..]));
    if (last <= 0)
    {
      return false;
    }

    tick = new MStockWebSocketTick(token, last, 0, 0, 0, 0, ResolveExchange(token), null);
    return true;
  }

  private static bool TryParseIndexPacket(ReadOnlySpan<byte> packet, int token, out MStockWebSocketTick tick)
  {
    tick = null!;
    if (packet.Length < 24)
    {
      return false;
    }

    var last = PriceFromBrokerRaw(token, BinaryPrimitives.ReadInt32BigEndian(packet[4..]));
    var high = PriceFromBrokerRaw(token, BinaryPrimitives.ReadInt32BigEndian(packet[8..]));
    var low = PriceFromBrokerRaw(token, BinaryPrimitives.ReadInt32BigEndian(packet[12..]));
    var open = PriceFromBrokerRaw(token, BinaryPrimitives.ReadInt32BigEndian(packet[16..]));
    var close = PriceFromBrokerRaw(token, BinaryPrimitives.ReadInt32BigEndian(packet[20..]));
    DateTimeOffset? exchangeTs = null;
    if (packet.Length >= 32)
    {
      exchangeTs = UnixFromBrokerInt(BinaryPrimitives.ReadInt32BigEndian(packet[28..]));
    }

    if (last <= 0)
    {
      return false;
    }

    tick = new MStockWebSocketTick(
      token,
      last,
      open,
      high,
      low,
      close,
      ResolveExchange(token),
      exchangeTs);
    return true;
  }

  private static bool TryParseQuotePacket(ReadOnlySpan<byte> packet, int token, out MStockWebSocketTick tick)
  {
    tick = null!;
    var last = PriceFromBrokerRaw(token, BinaryPrimitives.ReadInt32BigEndian(packet[4..]));
    if (last <= 0)
    {
      return false;
    }

    var open = packet.Length >= 32 ? PriceFromBrokerRaw(token, BinaryPrimitives.ReadInt32BigEndian(packet[28..])) : 0;
    var high = packet.Length >= 36 ? PriceFromBrokerRaw(token, BinaryPrimitives.ReadInt32BigEndian(packet[32..])) : 0;
    var low = packet.Length >= 40 ? PriceFromBrokerRaw(token, BinaryPrimitives.ReadInt32BigEndian(packet[36..])) : 0;
    var close = packet.Length >= 44 ? PriceFromBrokerRaw(token, BinaryPrimitives.ReadInt32BigEndian(packet[40..])) : 0;
    DateTimeOffset? exchangeTs = packet.Length >= 64
      ? UnixFromBrokerInt(BinaryPrimitives.ReadInt32BigEndian(packet[60..]))
      : null;
    tick = new MStockWebSocketTick(
      token,
      last,
      open,
      high,
      low,
      close,
      ResolveExchange(token),
      exchangeTs);
    return true;
  }

  private static bool IsLikelyIndexToken(int token) =>
    IndexUniverse.TryResolveBoardByInstrumentToken(token, "NSE", out _)
    || IndexUniverse.TryResolveBoardByInstrumentToken(token, "BSE", out _);

  private static string ResolveExchange(int token)
  {
    if (IndexUniverse.TryResolveBoardByInstrumentToken(token, "BSE", out _))
    {
      return "BSE";
    }

    if (TradeWithBeast.Services.MarketData.CommodityUniverse.TryResolveBoardByToken(token, out _))
    {
      return "MCX";
    }

    return "NSE";
  }

  /// <summary>Backward-compatible name — prices are broker integer ticks divided per instrument segment.</summary>
  public static decimal PriceFromPaise(int raw) => PriceFromBrokerRaw(0, raw);

  public static decimal PriceFromBrokerRaw(int instrumentToken, int raw)
  {
    if (raw == 0)
    {
      return 0;
    }

    var divisor = (instrumentToken & 0xFF) switch
    {
      3 => 10_000_000m,
      6 => 10_000m,
      _ => 100m
    };

    var scaled = raw / divisor;
    if (scaled is > 0 and < 50_000_000)
    {
      return scaled;
    }

    return raw;
  }

  private static DateTimeOffset? UnixFromBrokerInt(int raw)
  {
    if (raw <= 0)
    {
      return null;
    }

    return raw > 2_000_000_000
      ? DateTimeOffset.FromUnixTimeMilliseconds(raw)
      : DateTimeOffset.FromUnixTimeSeconds(raw);
  }
}