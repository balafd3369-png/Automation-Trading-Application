using System.Text.Json.Serialization;

namespace TradeWithBeast.Models;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ChartSource
{
  MStock,
  Dhan,
  Synthetic,
  Platform,
}