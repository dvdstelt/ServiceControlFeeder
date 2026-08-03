namespace ServiceControlFeeder.Web;

public sealed record SnapshotDto(
    bool Running,
    bool MonitoringEnabled,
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
    int Instances,
    double MessagesPerSecond,
    int ProcessingTimeMs,
    int ProcessingJitterMs,
    int CriticalTimeMs,
    double ErrorRatePercent,
    long Sent, long Processed, long Failed,
    double ProcessedRate, double FailedRate);

public sealed record FloodDto(bool Active, string Kind, string Endpoint, int Sent, int Target, bool Direct);

/// <summary>Inbound payload to update one endpoint's knobs. All fields optional.</summary>
public sealed class EndpointUpdateDto
{
    public bool? Enabled { get; set; }
    public double? MessagesPerSecond { get; set; }
    public int? ProcessingTimeMs { get; set; }
    public int? ProcessingJitterMs { get; set; }
    public int? CriticalTimeMs { get; set; }
    public double? ErrorRatePercent { get; set; }
}

public sealed class RunningUpdateDto
{
    public bool Running { get; set; }
}

public sealed class MonitoringUpdateDto
{
    public bool Enabled { get; set; }
}

public sealed class InstancesUpdateDto
{
    public int Instances { get; set; }
}

public sealed class FloodRequestDto
{
    public string Kind { get; set; } = "audit";
    public int Count { get; set; } = 10000;
    public int Rate { get; set; }
    public string? Endpoint { get; set; }

    /// <summary>
    /// When true the messages are written straight to the audit or error queue instead
    /// of being routed through the endpoint. Much faster, but nothing is processed.
    /// </summary>
    public bool Direct { get; set; }
}
