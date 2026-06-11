using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NServiceBus;
using ServiceControlFeeder.Configuration;
using ServiceControlFeeder.Endpoints;
using ServiceControlFeeder.Simulation;
using Endpoint = NServiceBus.Endpoint;

namespace ServiceControlFeeder.Hosting;

/// <summary>
/// Owns the lifetime of every NServiceBus endpoint the feeder runs: one or more
/// competing instances per configured logical endpoint, plus a single send-only
/// generator. Instances share the queue, so scaling them changes how ServicePulse
/// monitoring looks (instance count and per-instance breakdown), not throughput.
/// </summary>
public sealed class EndpointHost(
    IOptions<FeederConfig> options,
    SimulationState state,
    Stats stats,
    ILogger<EndpointHost> logger) : IHostedService
{
    readonly FeederConfig config = options.Value;
    readonly Dictionary<string, List<IEndpointInstance>> instances = new();
    readonly SemaphoreSlim scaleLock = new(1, 1);

    RoleDirectory directory = new();
    IEndpointInstance? sender;

    /// <summary>Send-only session the load generator and flood runner use to originate messages.</summary>
    public IMessageSession Sender =>
        sender ?? throw new InvalidOperationException("Endpoints have not started yet.");

    public string QueueFor(string logicalName) => config.EndpointPrefix + logicalName;

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        // Register every endpoint's queue by role first, so the saga can route
        // to Billing/Shipping regardless of startup order.
        directory = new RoleDirectory();
        foreach (var ep in state.Endpoints)
        {
            directory.Register(ep.Role, QueueFor(ep.Name));
        }

        foreach (var ep in state.Endpoints.OrderBy(e => e.Name))
        {
            var count = ep.Role == EndpointRole.Sales ? 1 : Math.Max(1, ep.Instances);
            var list = new List<IEndpointInstance>();
            for (var i = 0; i < count; i++)
            {
                logger.LogInformation("Starting endpoint {Endpoint} instance {Instance}/{Count} (role: {Role})",
                    QueueFor(ep.Name), i + 1, count, ep.Role);
                list.Add(await StartInstance(ep, i));
            }

            instances[ep.Name] = list;
            ep.Instances = list.Count;
        }

        logger.LogInformation("Starting message generator on transport {Transport}", config.Transport);
        sender = await Endpoint.Start(FeederEndpointBuilder.BuildSender("Generator", config));

        logger.LogInformation("All endpoints started ({Total} instance(s) in total)",
            instances.Values.Sum(l => l.Count));
    }

    /// <summary>
    /// Starts or stops competing instances of one endpoint until <paramref name="count"/>
    /// are running. Sales is fixed at one instance: the saga uses in-memory persistence
    /// per instance, so competing consumers would lose saga state.
    /// </summary>
    public async Task<(bool ok, string error)> ScaleTo(string logicalName, int count, CancellationToken cancellationToken = default)
    {
        if (!state.TryGet(logicalName, out var ep))
        {
            return (false, $"Unknown endpoint '{logicalName}'.");
        }

        if (count is < 1 or > 10)
        {
            return (false, "Instance count must be between 1 and 10.");
        }

        if (ep.Role == EndpointRole.Sales && count != 1)
        {
            return (false, "Sales runs the order saga with in-memory persistence; multiple instances would break saga correlation.");
        }

        await scaleLock.WaitAsync(cancellationToken);
        try
        {
            var list = instances[logicalName];

            while (list.Count < count)
            {
                logger.LogInformation("Scaling up {Endpoint} to instance {Instance}", QueueFor(logicalName), list.Count + 1);
                list.Add(await StartInstance(ep, list.Count));
            }

            while (list.Count > count)
            {
                logger.LogInformation("Scaling down {Endpoint} from instance {Instance}", QueueFor(logicalName), list.Count);
                var last = list[^1];
                list.RemoveAt(list.Count - 1);
                await last.Stop(cancellationToken);
            }

            ep.Instances = list.Count;
            return (true, "");
        }
        finally
        {
            scaleLock.Release();
        }
    }

    /// <summary>
    /// Turns metric reporting on or off across all endpoints. Because metrics is a
    /// startup-time feature, this restarts each instance with the new setting;
    /// instance counts are preserved.
    /// </summary>
    public async Task SetMonitoringEnabled(bool enabled, CancellationToken cancellationToken = default)
    {
        await scaleLock.WaitAsync(cancellationToken);
        try
        {
            if (state.MonitoringEnabled == enabled)
            {
                return;
            }

            state.MonitoringEnabled = enabled;
            logger.LogInformation("{Action} monitoring; restarting endpoints", enabled ? "Enabling" : "Disabling");

            foreach (var (name, list) in instances)
            {
                state.TryGet(name, out var ep);
                var count = list.Count;

                foreach (var instance in list)
                {
                    await instance.Stop(cancellationToken);
                }

                list.Clear();
                for (var i = 0; i < count; i++)
                {
                    list.Add(await StartInstance(ep!, i));
                }
            }
        }
        finally
        {
            scaleLock.Release();
        }
    }

    Task<IEndpointInstance> StartInstance(EndpointSettings ep, int instanceIndex)
    {
        var configuration = FeederEndpointBuilder.BuildProcessing(
            ep.Name, ep.Role, config, state, stats, directory,
            enableMetrics: state.MonitoringEnabled, instanceIndex);
        return Endpoint.Start(configuration);
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        if (sender is not null)
        {
            await sender.Stop(cancellationToken);
        }

        foreach (var instance in instances.Values.SelectMany(l => l))
        {
            await instance.Stop(cancellationToken);
        }
    }
}
