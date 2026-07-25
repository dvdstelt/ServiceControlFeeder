using NServiceBus;
using NServiceBus.Routing;
using NServiceBus.Transport;
using ServiceControlFeeder.Configuration;
using ServiceControlFeeder.Endpoints;
using ServiceControlFeeder.Transports;

namespace ServiceControlFeeder.Direct;

/// <summary>
/// Writes audit or error messages straight into ServiceControl's queues, bypassing the
/// simulated endpoints entirely.
///
/// The normal flood path costs a send, a receive, a handler invocation and then an audit
/// send per message, all bounded by endpoint concurrency, so 100.000 messages take a
/// long time. Here each message is a single queue write, dispatched in batches through
/// the raw transport dispatcher (no NServiceBus pipeline, no endpoints, no license),
/// which is orders of magnitude faster. The trade-off: nothing is really processed, so
/// no monitoring data is produced and the endpoints stay idle.
/// </summary>
public sealed class DirectQueueWriter : IAsyncDisposable
{
    /// <summary>Messages per Dispatch call. Batching is where most of the speed comes from.</summary>
    const int BatchSize = 500;

    readonly TransportInfrastructure infrastructure;
    readonly string auditAddress;
    readonly string errorAddress;

    DirectQueueWriter(TransportInfrastructure infrastructure, string auditAddress, string errorAddress)
    {
        this.infrastructure = infrastructure;
        this.auditAddress = auditAddress;
        this.errorAddress = errorAddress;
    }

    public static async Task<DirectQueueWriter> CreateAsync(FeederConfig config, CancellationToken cancellationToken = default)
    {
        var transport = TransportFactory.Create(config);

        // Raw mode: no CoreSettings, no receivers, only the two queues we send to.
        var hostSettings = new HostSettings(
            "ServiceControlFeeder.Direct",
            "ServiceControl Feeder (direct queue writer)",
            new StartupDiagnosticEntries(),
            (_, _, _) => { },
            setupInfrastructure: true);

        var infrastructure = await transport.Initialize(
            hostSettings,
            receivers: [],
            sendingAddresses: [config.Queues.Audit, config.Queues.Error],
            cancellationToken);

        // Initialize takes the configured names, but the dispatcher wants transport
        // addresses, which for some transports differ (SQS applies its queue name
        // prefix, SQL Server can qualify with a schema). Translate after the fact.
        return new DirectQueueWriter(
            infrastructure,
            infrastructure.ToTransportAddress(new QueueAddress(config.Queues.Audit)),
            infrastructure.ToTransportAddress(new QueueAddress(config.Queues.Error)));
    }

    /// <summary>
    /// Writes <paramref name="count"/> messages to the audit or error queue, reporting
    /// the running total after each batch. Returns the number actually written.
    /// </summary>
    public async Task<int> WriteAsync(DirectWriteOptions options, Action<int>? onProgress = null, CancellationToken cancellationToken = default)
    {
        var factory = new ServiceControlMessageFactory(
            options.ProcessingQueue,
            options.OriginatingQueue,
            options.Role,
            options.ProcessingTimeMs,
            options.ProcessingJitterMs,
            options.CriticalTimeMs);

        var destination = new UnicastAddressTag(options.IsError ? errorAddress : auditAddress);
        var transaction = new TransportTransaction();
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        var written = 0;

        while (written < options.Count)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var size = Math.Min(BatchSize, options.Count - written);
            var batch = new TransportOperation[size];
            for (var i = 0; i < size; i++)
            {
                var message = options.IsError ? factory.CreateError() : factory.CreateAudit();
                batch[i] = new TransportOperation(message, destination);
            }

            await infrastructure.Dispatcher.Dispatch(new TransportOperations(batch), transaction, cancellationToken);

            written += size;
            onProgress?.Invoke(written);

            if (options.RatePerSecond > 0)
            {
                var due = TimeSpan.FromSeconds((double)written / options.RatePerSecond);
                var wait = due - stopwatch.Elapsed;
                if (wait > TimeSpan.Zero)
                {
                    await Task.Delay(wait, cancellationToken);
                }
            }
        }

        return written;
    }

    public async ValueTask DisposeAsync() => await infrastructure.Shutdown(CancellationToken.None);
}

/// <summary>What to write, and what the messages should claim about themselves.</summary>
public sealed class DirectWriteOptions
{
    public required bool IsError { get; init; }

    /// <summary>Queue name the messages claim to have been processed by, e.g. "Feeder.Sales".</summary>
    public required string ProcessingQueue { get; init; }

    /// <summary>Queue name the messages claim to originate from.</summary>
    public required string OriginatingQueue { get; init; }

    public required int Count { get; init; }

    /// <summary>Messages per second; 0 writes as fast as the broker accepts them.</summary>
    public int RatePerSecond { get; init; }

    public EndpointRole Role { get; init; } = EndpointRole.Generic;
    public int ProcessingTimeMs { get; init; } = 50;
    public int ProcessingJitterMs { get; init; } = 25;
    public int CriticalTimeMs { get; init; }
}
