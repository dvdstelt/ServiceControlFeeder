using NServiceBus;
using ServiceControlFeeder.Messages;

namespace ServiceControlFeeder.Simulation;

/// <summary>
/// The shared "do some work" routine every handler and saga step runs. Processing
/// time and failure odds come from the endpoint's live settings (so dashboard
/// changes apply immediately, including to in-flight conversation hops), unless a
/// flood stamped explicit override headers on the message.
/// </summary>
public sealed class SimulatedWork(EndpointIdentity identity, SimulationState state, Stats stats)
{
    public async Task Execute(IMessageHandlerContext context)
    {
        state.TryGet(identity.Name, out var settings);

        var delayMs = ResolveDelay(context, settings);
        if (delayMs > 0)
        {
            // Drives the "Processing Time" metric in ServicePulse monitoring.
            await Task.Delay(delayMs, context.CancellationToken);
        }

        if (ShouldFail(context, settings))
        {
            stats.RecordFailed(identity.Name);

            // Recoverability is configured with zero retries, so this goes straight
            // to the error queue and shows up as a failed message in ServicePulse.
            throw SimulatedExceptions.CreateRandom(identity.Name);
        }

        stats.RecordProcessed(identity.Name);
    }

    static int ResolveDelay(IMessageHandlerContext context, EndpointSettings? settings)
    {
        if (context.MessageHeaders.TryGetValue(FeederHeaders.ProcessMs, out var raw) &&
            int.TryParse(raw, out var overrideMs))
        {
            return Math.Max(0, overrideMs);
        }

        if (settings is null)
        {
            return 0;
        }

        var ms = settings.ProcessingTimeMs;
        if (settings.ProcessingJitterMs > 0)
        {
            ms += Random.Shared.Next(-settings.ProcessingJitterMs, settings.ProcessingJitterMs + 1);
        }

        return Math.Max(0, ms);
    }

    static bool ShouldFail(IMessageHandlerContext context, EndpointSettings? settings)
    {
        if (context.MessageHeaders.TryGetValue(FeederHeaders.Fail, out var fail))
        {
            return fail.Equals("true", StringComparison.OrdinalIgnoreCase);
        }

        return settings is not null &&
               settings.ErrorRatePercent > 0 &&
               Random.Shared.NextDouble() * 100 < settings.ErrorRatePercent;
    }
}
