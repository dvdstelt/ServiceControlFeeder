using NServiceBus;
using ServiceControlFeeder.Configuration;
using ServiceControlFeeder.Direct;
using ServiceControlFeeder.Endpoints;
using ServiceControlFeeder.Hosting;
using ServiceControlFeeder.Messages;
using ServiceControlFeeder.Simulation;
using Endpoint = NServiceBus.Endpoint;

namespace ServiceControlFeeder.Flood;

/// <summary>
/// Headless flood mode (--flood audit|error). Stands up a single dedicated endpoint,
/// blasts it with the requested number of messages, waits for them to drain into
/// ServiceControl's audit or error queue, then exits.
/// </summary>
public static class FloodRunner
{
    const string LogicalName = "Flood";

    public static async Task<int> RunAsync(FeederConfig config, FloodOptions options, CancellationToken cancellationToken)
    {
        if (options.Direct)
        {
            return await RunDirectAsync(config, options, cancellationToken);
        }

        if (options.Concurrency is > 0)
        {
            config.MaxConcurrency = options.Concurrency.Value;
        }

        var stats = new Stats();
        var isError = options.Kind == "error";

        Console.WriteLine($"Flood mode: {options.Count:n0} {options.Kind} message(s) " +
                          $"via {config.Transport} (rate: {(options.Rate > 0 ? options.Rate + "/s" : "unbounded")}, " +
                          $"concurrency: {config.MaxConcurrency})");

        // The dedicated flood endpoint has no entry in the simulation state, so its
        // behaviour is driven entirely by the override headers stamped on each message.
        var state = new SimulationState(config);
        var processing = await Endpoint.Start(FeederEndpointBuilder.BuildProcessing(
            LogicalName, EndpointRole.Generic, config, state, stats, new RoleDirectory(), enableMetrics: false));
        var sender = await Endpoint.Start(FeederEndpointBuilder.BuildSender("FloodGenerator", config));

        var destination = config.EndpointPrefix + LogicalName;
        var sw = System.Diagnostics.Stopwatch.StartNew();

        try
        {
            await SendAll(sender, destination, isError, options, cancellationToken);
            Console.WriteLine($"Sent {options.Count:n0} message(s) in {sw.Elapsed.TotalSeconds:n1}s. Waiting for drain...");
            await WaitForDrain(stats, options.Count, cancellationToken);
        }
        finally
        {
            await sender.Stop(CancellationToken.None);
            await processing.Stop(CancellationToken.None);
        }

        var c = stats.For(LogicalName).Snapshot();
        Console.WriteLine($"Done in {sw.Elapsed.TotalSeconds:n1}s. Processed: {c.Processed:n0}, Failed: {c.Failed:n0}.");
        return 0;
    }

    /// <summary>
    /// --direct: no endpoints, no processing. The messages are assembled with the headers
    /// ServiceControl expects and written straight to the audit or error queue, so the
    /// only limit is how fast the broker accepts them.
    /// </summary>
    static async Task<int> RunDirectAsync(FeederConfig config, FloodOptions options, CancellationToken cancellationToken)
    {
        Console.WriteLine($"Flood mode (direct to {(options.Kind == "error" ? config.Queues.Error : config.Queues.Audit)}): " +
                          $"{options.Count:n0} {options.Kind} message(s) via {config.Transport} " +
                          $"(rate: {(options.Rate > 0 ? options.Rate + "/s" : "unbounded")})");

        var sw = System.Diagnostics.Stopwatch.StartNew();
        var lastReport = 0;

        await using var writer = await DirectQueueWriter.CreateAsync(config, cancellationToken);

        var written = await writer.WriteAsync(new DirectWriteOptions
        {
            IsError = options.Kind == "error",
            ProcessingQueue = config.EndpointPrefix + LogicalName,
            OriginatingQueue = config.EndpointPrefix + "FloodGenerator",
            Count = options.Count,
            RatePerSecond = options.Rate
        }, progress =>
        {
            if (progress - lastReport >= Math.Max(1, options.Count / 20))
            {
                Console.WriteLine($"  written {progress:n0}/{options.Count:n0}");
                lastReport = progress;
            }
        }, cancellationToken);

        Console.WriteLine($"Done in {sw.Elapsed.TotalSeconds:n1}s. Written: {written:n0} " +
                          $"({written / Math.Max(0.001, sw.Elapsed.TotalSeconds):n0}/s).");
        return 0;
    }

    static async Task SendAll(IMessageSession sender, string destination, bool isError, FloodOptions options, CancellationToken token)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        for (var sent = 0; sent < options.Count; sent++)
        {
            token.ThrowIfCancellationRequested();

            var sendOptions = new SendOptions();
            sendOptions.SetDestination(destination);
            sendOptions.SetHeader(FeederHeaders.ProcessMs, "0");
            // Explicit override either way: error floods always fail, audit floods
            // never do, regardless of any error-rate dice.
            sendOptions.SetHeader(FeederHeaders.Fail, isError ? "true" : "false");

            await sender.Send(MessageFactory.CreateRandom(Random.Shared), sendOptions, token);

            if (options.Rate > 0)
            {
                var due = TimeSpan.FromSeconds((double)(sent + 1) / options.Rate);
                var wait = due - sw.Elapsed;
                if (wait > TimeSpan.Zero)
                {
                    await Task.Delay(wait, token);
                }
            }
        }
    }

    static async Task WaitForDrain(Stats stats, int count, CancellationToken token)
    {
        var lastReport = 0L;
        while (!token.IsCancellationRequested)
        {
            var c = stats.For(LogicalName).Snapshot();
            var handled = c.Processed + c.Failed;
            if (handled >= count)
            {
                return;
            }

            if (handled - lastReport >= Math.Max(1, count / 20))
            {
                Console.WriteLine($"  drained {handled:n0}/{count:n0}");
                lastReport = handled;
            }

            await Task.Delay(500, token);
        }
    }
}
