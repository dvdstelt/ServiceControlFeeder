using System.Collections.Concurrent;
using ServiceControlFeeder.Configuration;
using ServiceControlFeeder.Endpoints;

namespace ServiceControlFeeder.Simulation;

/// <summary>
/// Live, mutable knobs for the continuous simulation. The web API writes to it,
/// the load generator reads from it. Thread-safe for the simple field updates we do.
/// </summary>
public sealed class SimulationState
{
    readonly ConcurrentDictionary<string, EndpointSettings> endpoints = new();

    public SimulationState(FeederConfig config)
    {
        Transport = config.Transport;
        foreach (var ep in config.Endpoints)
        {
            endpoints[ep.Name] = new EndpointSettings
            {
                Name = ep.Name,
                Role = EndpointRoles.Resolve(ep.Role, ep.Name),
                Enabled = ep.Enabled,
                MessagesPerSecond = ep.MessagesPerSecond,
                ProcessingTimeMinMs = Math.Max(0, Math.Min(ep.ProcessingTimeMinMs, ep.ProcessingTimeMaxMs)),
                ProcessingTimeMaxMs = Math.Max(0, Math.Max(ep.ProcessingTimeMinMs, ep.ProcessingTimeMaxMs)),
                CriticalTimeMinMs = Math.Max(0, Math.Min(ep.CriticalTimeMinMs, ep.CriticalTimeMaxMs)),
                CriticalTimeMaxMs = Math.Max(0, Math.Max(ep.CriticalTimeMinMs, ep.CriticalTimeMaxMs)),
                ErrorRatePercent = ep.ErrorRatePercent
            };
        }
    }

    /// <summary>Master switch for the continuous feed.</summary>
    public volatile bool Running = true;

    /// <summary>Configured transport name, for display only.</summary>
    public string Transport { get; }

    public IReadOnlyCollection<EndpointSettings> Endpoints => endpoints.Values.ToArray();

    public bool TryGet(string name, out EndpointSettings settings) => endpoints.TryGetValue(name, out settings!);
}

/// <summary>Per-endpoint tunables. Mutated in place from the UI.</summary>
public sealed class EndpointSettings
{
    public required string Name { get; init; }
    public EndpointRole Role { get; init; } = EndpointRole.Generic;
    public volatile bool Enabled = true;

    // Doubles aren't guaranteed atomic on every platform, but for a control panel
    // feeding a load generator the occasional torn read is harmless.
    public double MessagesPerSecond;
    public int ProcessingTimeMinMs;
    public int ProcessingTimeMaxMs;
    public int CriticalTimeMinMs;
    public int CriticalTimeMaxMs;
    public double ErrorRatePercent;

    /// <summary>Uniformly random processing time within the configured range.</summary>
    public int SampleProcessingTimeMs() => Sample(ProcessingTimeMinMs, ProcessingTimeMaxMs);

    /// <summary>Uniformly random extra delivery delay within the configured range.</summary>
    public int SampleCriticalTimeMs() => Sample(CriticalTimeMinMs, CriticalTimeMaxMs);

    static int Sample(int min, int max)
    {
        var lo = Math.Max(0, Math.Min(min, max));
        var hi = Math.Max(0, Math.Max(min, max));
        return lo == hi ? lo : Random.Shared.Next(lo, hi + 1);
    }
}
