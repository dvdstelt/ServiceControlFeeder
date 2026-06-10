using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NServiceBus;
using ServiceControlFeeder.Simulation;

namespace ServiceControlFeeder.Hosting;

/// <summary>
/// The continuous feed. Every tick it sends, per endpoint, the number of messages
/// implied by that endpoint's configured rate, stamping headers that drive
/// processing time, critical time and the occasional failure.
/// </summary>
public sealed class LoadGenerator(
    EndpointHost host,
    SimulationState state,
    Stats stats,
    ILogger<LoadGenerator> logger) : BackgroundService
{
    static readonly TimeSpan Tick = TimeSpan.FromMilliseconds(100);

    readonly Dictionary<string, double> pending = new();

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        const double dtSeconds = 0.1;
        logger.LogInformation("Load generator running");

        using var timer = new PeriodicTimer(Tick);
        while (await SafeWait(timer, stoppingToken))
        {
            if (!state.Running)
            {
                continue;
            }

            var sends = new List<Task>();
            foreach (var ep in state.Endpoints)
            {
                if (!ep.Enabled || ep.MessagesPerSecond <= 0)
                {
                    continue;
                }

                pending.TryGetValue(ep.Name, out var carry);
                carry += ep.MessagesPerSecond * dtSeconds;
                var count = (int)carry;
                pending[ep.Name] = carry - count;

                for (var i = 0; i < count; i++)
                {
                    sends.Add(SendOne(ep, stoppingToken));
                }
            }

            if (sends.Count > 0)
            {
                try
                {
                    await Task.WhenAll(sends);
                }
                catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
                {
                    logger.LogError(ex, "Error while sending simulated messages");
                }
            }
        }
    }

    async Task SendOne(EndpointSettings ep, CancellationToken cancellationToken)
    {
        // Processing time and failures are decided by the handlers from the
        // endpoint's live settings; the generator only picks the message and
        // optionally delays delivery to inflate critical time.
        var message = MessageFactory.CreateFor(ep.Role, Random.Shared);

        var options = new SendOptions();
        options.SetDestination(host.QueueFor(ep.Name));

        var criticalMs = ep.SampleCriticalTimeMs();
        if (criticalMs > 0)
        {
            // Delaying delivery widens the gap between "sent" and "processed",
            // which is exactly what ServiceControl reports as critical time.
            options.DelayDeliveryWith(TimeSpan.FromMilliseconds(criticalMs));
        }

        await host.Sender.Send(message, options, cancellationToken);
        stats.RecordSent(ep.Name);
    }

    static async Task<bool> SafeWait(PeriodicTimer timer, CancellationToken token)
    {
        try
        {
            return await timer.WaitForNextTickAsync(token);
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }
}
