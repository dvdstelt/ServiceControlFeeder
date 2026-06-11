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
                Instances = Math.Max(1, ep.Instances),
                ProcessingTimeMs = ep.ProcessingTimeMs,
                ProcessingJitterMs = ep.ProcessingJitterMs,
                CriticalTimeMs = ep.CriticalTimeMs,
                ErrorRatePercent = ep.ErrorRatePercent
            };
        }
    }

    /// <summary>
    /// Master switch for the continuous feed. Starts paused so connecting to a
    /// broker never silently begins generating traffic; the dashboard shows a
    /// banner until the feed is started.
    /// </summary>
    public volatile bool Running;

    /// <summary>
    /// Whether the endpoints report metrics to the monitoring instance. Toggling
    /// this restarts the endpoints (metrics is a startup-time feature), so it is a
    /// separate control from <see cref="Running"/>. When off, no metric traffic is
    /// sent to ServiceControl even while the endpoints stay up.
    /// </summary>
    public volatile bool MonitoringEnabled = true;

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
    public int ProcessingTimeMs;
    public int ProcessingJitterMs;
    public int CriticalTimeMs;
    public double ErrorRatePercent;

    /// <summary>Current number of running instances; kept in sync by EndpointHost.</summary>
    public volatile int Instances = 1;
}
