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
/// Owns the lifetime of every NServiceBus endpoint the feeder runs: one processing
/// endpoint per configured logical endpoint, plus a single send-only generator.
/// </summary>
public sealed class EndpointHost(
    IOptions<FeederConfig> options,
    SimulationState state,
    Stats stats,
    ILogger<EndpointHost> logger) : IHostedService
{
    readonly FeederConfig config = options.Value;
    readonly List<IEndpointInstance> processing = new();

    IEndpointInstance? sender;

    /// <summary>Send-only session the load generator and flood runner use to originate messages.</summary>
    public IMessageSession Sender =>
        sender ?? throw new InvalidOperationException("Endpoints have not started yet.");

    public string QueueFor(string logicalName) => config.EndpointPrefix + logicalName;

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        // Register every endpoint's queue by role first, so the saga can route
        // to Billing/Shipping regardless of startup order.
        var directory = new RoleDirectory();
        foreach (var ep in state.Endpoints)
        {
            directory.Register(ep.Role, QueueFor(ep.Name));
        }

        foreach (var ep in state.Endpoints.OrderBy(e => e.Name))
        {
            logger.LogInformation("Starting endpoint {Endpoint} (role: {Role})", QueueFor(ep.Name), ep.Role);
            var configuration = FeederEndpointBuilder.BuildProcessing(
                ep.Name, ep.Role, config, state, stats, directory, enableMetrics: true);
            processing.Add(await Endpoint.Start(configuration));
        }

        logger.LogInformation("Starting message generator on transport {Transport}", config.Transport);
        sender = await Endpoint.Start(FeederEndpointBuilder.BuildSender("Generator", config));

        logger.LogInformation("All {Count} endpoint(s) started", processing.Count);
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        if (sender is not null)
        {
            await sender.Stop(cancellationToken);
        }

        foreach (var instance in processing)
        {
            await instance.Stop(cancellationToken);
        }
    }
}
