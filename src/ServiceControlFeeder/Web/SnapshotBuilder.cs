using ServiceControlFeeder.Hosting;
using ServiceControlFeeder.Simulation;

namespace ServiceControlFeeder.Web;

/// <summary>Holds the most recent snapshot so the REST endpoint and new SignalR clients get data immediately.</summary>
public sealed class SnapshotHolder
{
    volatile SnapshotDto? latest;
    public SnapshotDto? Latest => latest;
    public void Set(SnapshotDto snapshot) => latest = snapshot;
}

/// <summary>Composes a <see cref="SnapshotDto"/> from current state, optionally with per-bucket rates.</summary>
public static class SnapshotBuilder
{
    public static SnapshotDto Build(
        SimulationState state,
        Stats stats,
        FloodCoordinator flood,
        IReadOnlyDictionary<string, RateSample>? rates = null)
    {
        var endpoints = new List<EndpointDto>();
        long totalSent = 0, totalProcessed = 0, totalFailed = 0;
        double totalSentRate = 0, totalProcessedRate = 0, totalFailedRate = 0;

        foreach (var ep in state.Endpoints.OrderBy(e => e.Name))
        {
            var c = stats.For(ep.Name).Snapshot();
            totalSent += c.Sent;
            totalProcessed += c.Processed;
            totalFailed += c.Failed;

            var r = rates?.GetValueOrDefault(ep.Name) ?? default;
            totalSentRate += r.Sent;
            totalProcessedRate += r.Processed;
            totalFailedRate += r.Failed;

            endpoints.Add(new EndpointDto(
                ep.Name, ep.Role.ToString(), ep.Enabled, ep.Instances, ep.MessagesPerSecond, ep.ProcessingTimeMs,
                ep.ProcessingJitterMs, ep.CriticalTimeMs, ep.ErrorRatePercent, c.Sent, c.Processed, c.Failed,
                r.Processed, r.Failed));
        }

        // Fold flood traffic into the totals so the dashboard reflects it.
        if (rates is not null && rates.TryGetValue(Stats.FloodBucket, out var floodRate))
        {
            totalSentRate += floodRate.Sent;
        }

        var totals = new TotalsDto(totalSent, totalProcessed, totalFailed,
            totalSentRate, totalProcessedRate, totalFailedRate);

        var f = flood.Status;
        var floodDto = new FloodDto(f.Active, f.Kind, f.Endpoint, f.Sent, f.Target, f.Direct);

        return new SnapshotDto(state.Running, state.MonitoringEnabled, state.Transport, totals, endpoints, floodDto);
    }
}

public readonly record struct RateSample(double Sent, double Processed, double Failed);
