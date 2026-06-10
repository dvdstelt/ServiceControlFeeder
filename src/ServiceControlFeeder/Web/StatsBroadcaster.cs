using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Hosting;
using ServiceControlFeeder.Hosting;
using ServiceControlFeeder.Simulation;

namespace ServiceControlFeeder.Web;

/// <summary>Once a second, computes rates from counter deltas and pushes a snapshot to all clients.</summary>
public sealed class StatsBroadcaster(
    SimulationState state,
    Stats stats,
    FloodCoordinator flood,
    SnapshotHolder holder,
    IHubContext<StatsHub> hub) : BackgroundService
{
    readonly Dictionary<string, CountersSnapshot> previous = new();

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
        while (true)
        {
            try
            {
                if (!await timer.WaitForNextTickAsync(stoppingToken))
                {
                    return;
                }
            }
            catch (OperationCanceledException)
            {
                return;
            }

            var rates = ComputeRates();
            var snapshot = SnapshotBuilder.Build(state, stats, flood, rates);
            holder.Set(snapshot);

            try
            {
                await hub.Clients.All.SendAsync("snapshot", snapshot, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    Dictionary<string, RateSample> ComputeRates()
    {
        var rates = new Dictionary<string, RateSample>();
        foreach (var name in stats.Names)
        {
            var now = stats.For(name).Snapshot();
            previous.TryGetValue(name, out var was);
            rates[name] = new RateSample(
                Math.Max(0, now.Sent - was.Sent),
                Math.Max(0, now.Processed - was.Processed),
                Math.Max(0, now.Failed - was.Failed));
            previous[name] = now;
        }

        return rates;
    }
}
