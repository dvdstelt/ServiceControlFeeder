namespace ServiceControlFeeder.Web;

public sealed record SnapshotDto(
    bool Running,
    string Transport,
    TotalsDto Totals,
    IReadOnlyList<EndpointDto> Endpoints,
    FloodDto Flood);

public sealed record TotalsDto(
    long Sent, long Processed, long Failed,
    double SentRate, double ProcessedRate, double FailedRate);

public sealed record EndpointDto(
    string Name,
    string Role,
    bool Enabled,
    double MessagesPerSecond,
    int ProcessingTimeMinMs,
    int ProcessingTimeMaxMs,
    int CriticalTimeMinMs,
    int CriticalTimeMaxMs,
    double ErrorRatePercent,
    long Sent, long Processed, long Failed,
    double ProcessedRate, double FailedRate);

public sealed record FloodDto(bool Active, string Kind, string Endpoint, int Sent, int Target);

/// <summary>Inbound payload to update one endpoint's knobs. All fields optional.</summary>
public sealed class EndpointUpdateDto
{
    public bool? Enabled { get; set; }
    public double? MessagesPerSecond { get; set; }
    public int? ProcessingTimeMinMs { get; set; }
    public int? ProcessingTimeMaxMs { get; set; }
    public int? CriticalTimeMinMs { get; set; }
    public int? CriticalTimeMaxMs { get; set; }
    public double? ErrorRatePercent { get; set; }
}

public sealed class RunningUpdateDto
{
    public bool Running { get; set; }
}

public sealed class FloodRequestDto
{
    public string Kind { get; set; } = "audit";
    public int Count { get; set; } = 10000;
    public int Rate { get; set; }
    public string? Endpoint { get; set; }
}
