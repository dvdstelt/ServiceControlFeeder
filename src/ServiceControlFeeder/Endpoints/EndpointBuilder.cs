using Microsoft.Extensions.DependencyInjection;
using NServiceBus;
using ServiceControlFeeder.Configuration;
using ServiceControlFeeder.Simulation;
using ServiceControlFeeder.Transports;

namespace ServiceControlFeeder.Endpoints;

/// <summary>Builds the NServiceBus endpoints the feeder runs.</summary>
public static class FeederEndpointBuilder
{
    // All endpoints share this assembly, so assembly scanning would otherwise
    // activate every handler (and the saga) on every endpoint. Each role keeps
    // only its own handler types; the rest are excluded from scanning.
    static readonly Type[] AllRoleSpecificTypes =
    [
        typeof(OrderSaga),
        typeof(ProcessPaymentHandler),
        typeof(SendInvoiceHandler),
        typeof(ShipOrderHandler),
        typeof(GenerateReportHandler),
        typeof(GenericFeederHandler)
    ];

    static Type[] TypesFor(EndpointRole role) => role switch
    {
        EndpointRole.Sales => [typeof(OrderSaga)],
        EndpointRole.Billing => [typeof(ProcessPaymentHandler), typeof(SendInvoiceHandler)],
        EndpointRole.Shipping => [typeof(ShipOrderHandler)],
        EndpointRole.Reporting => [typeof(GenerateReportHandler)],
        _ => [typeof(GenericFeederHandler)]
    };

    /// <summary>
    /// A processing endpoint that audits to ServiceControl, forwards failures to the
    /// error queue and reports metrics to the monitoring instance.
    /// </summary>
    public static EndpointConfiguration BuildProcessing(
        string logicalName,
        EndpointRole role,
        FeederConfig config,
        SimulationState state,
        Stats stats,
        RoleDirectory directory,
        bool enableMetrics,
        int instanceIndex = 0)
    {
        var queueName = config.EndpointPrefix + logicalName;
        var endpointConfiguration = new EndpointConfiguration(queueName);

        endpointConfiguration.UseSerialization<SystemJsonSerializer>();
        endpointConfiguration.UseTransport(TransportFactory.Create(config));
        endpointConfiguration.UsePersistence<NonDurablePersistence>();
        endpointConfiguration.EnableInstallers();
        ApplyLicense(endpointConfiguration, config);

        endpointConfiguration.AuditProcessedMessagesTo(config.Queues.Audit);
        endpointConfiguration.SendFailedMessagesTo(config.Queues.Error);

        if (role == EndpointRole.Sales)
        {
            // Saga state changes go to the audit queue (where the audit instance
            // ingests them), not the main ServiceControl queue. Modern ServiceControl
            // warns and re-forwards if these land in the ServiceControl queue instead.
            endpointConfiguration.AuditSagaStateChanges(config.Queues.Audit);
        }

        var scanner = endpointConfiguration.AssemblyScanner();
        scanner.ExcludeTypes(AllRoleSpecificTypes.Except(TypesFor(role)).ToArray());

        // Fail fast: a throwing handler should reach the error queue immediately
        // rather than being retried, so the feed stays predictable.
        var recoverability = endpointConfiguration.Recoverability();
        recoverability.Immediate(i => i.NumberOfRetries(0));
        recoverability.Delayed(d => d.NumberOfRetries(0));

        endpointConfiguration.LimitMessageProcessingConcurrencyTo(config.MaxConcurrency);

        if (enableMetrics)
        {
            // The instance id is what ServicePulse monitoring groups by; a unique id
            // per competing instance makes each show up as a separate instance.
            var metrics = endpointConfiguration.EnableMetrics();
            metrics.SendMetricDataToServiceControl(
                config.Queues.Monitoring,
                TimeSpan.FromSeconds(Math.Max(1, config.MetricsIntervalSeconds)),
                instanceId: $"{queueName}-{instanceIndex + 1}");
        }

        endpointConfiguration.RegisterComponents(services =>
        {
            services.AddSingleton(new EndpointIdentity(logicalName));
            services.AddSingleton(state);
            services.AddSingleton(stats);
            services.AddSingleton(directory);
            services.AddSingleton<SimulatedWork>();
        });

        return endpointConfiguration;
    }

    /// <summary>A send-only endpoint used by the load generator and flood runner to originate messages.</summary>
    public static EndpointConfiguration BuildSender(string logicalName, FeederConfig config)
    {
        var endpointConfiguration = new EndpointConfiguration(config.EndpointPrefix + logicalName);

        endpointConfiguration.UseSerialization<SystemJsonSerializer>();
        endpointConfiguration.UseTransport(TransportFactory.Create(config));
        endpointConfiguration.EnableInstallers();
        endpointConfiguration.SendOnly();
        ApplyLicense(endpointConfiguration, config);

        return endpointConfiguration;
    }

    static void ApplyLicense(EndpointConfiguration endpointConfiguration, FeederConfig config)
    {
        if (!string.IsNullOrWhiteSpace(config.License.Path) && File.Exists(config.License.Path))
        {
            endpointConfiguration.LicensePath(config.License.Path);
            return;
        }

        var envVar = string.IsNullOrWhiteSpace(config.License.EnvVar) ? "NSB_LICENSE" : config.License.EnvVar;
        var licenseText = Environment.GetEnvironmentVariable(envVar);
        if (!string.IsNullOrWhiteSpace(licenseText))
        {
            endpointConfiguration.License(licenseText);
        }
        // Otherwise fall back to NServiceBus trial behaviour.
    }
}
