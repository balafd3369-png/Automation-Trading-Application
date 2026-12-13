namespace TradeWithBeast.Models;

public sealed record ChartDebugOhlcDto(
  long Time,
  decimal Open,
  decimal High,
  decimal Low,
  decimal Close,
  string? TimeIst = null);

public sealed record ChartDebugPipelineStep(
  string Step,
  DateTimeOffset TimestampUtc,
  int BarCount,
  ChartDebugOhlcDto? FirstCandle,
  ChartDebugOhlcDto? LastCandle);

public sealed record ChartDebugMappingDto(
  string RequestSymbol,
  string BoardSymbol,
  string? DhanSegment,
  string? DhanInstrumentType,
  int? DhanSecurityId,
  string RequestInterval,
  string TwbMappedInterval,
  string? DhanApiIntervalMinutes,
  string FromIst,
  string ToIst,
  string IstSessionDate,
  string TimezoneNote,
  string? SymbolMappingNote);

public sealed record ChartDebugDivergenceDto(
  bool IdenticalToDhanRest,
  int? DivergenceIndex,
  long? DivergenceTimeUnix,
  string? DivergenceTimeIst,
  ChartDebugOhlcDto? DhanRestAtDivergence,
  ChartDebugOhlcDto? ServedAtDivergence,
  string? Reason);

public sealed record ChartDebugResponse(
  ChartSource ChartSource,
  string Symbol,
  string Interval,
  int BarCount,
  ChartDebugOhlcDto? FirstCandle,
  ChartDebugOhlcDto? LastCandle,
  IReadOnlyList<ChartDebugOhlcDto> VisibleBars,
  IReadOnlyList<ChartDebugPipelineStep> Pipeline,
  ChartDebugMappingDto Mapping,
  ChartDebugDivergenceDto ComparisonToDhanRest);