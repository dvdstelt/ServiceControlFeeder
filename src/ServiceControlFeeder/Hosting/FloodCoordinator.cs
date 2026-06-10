using Microsoft.Extensions.Logging;
using NServiceBus;
using ServiceControlFeeder.Messages;
using ServiceControlFeeder.Simulation;

namespace ServiceControlFeeder.Hosting;

/// <summary>
/// Runs an in-process flood: a burst of audit or error messages aimed at one
/// endpoint, on top of (or instead of) the continuous feed. Triggered from the web UI.
/// </summary>
public sealed class FloodCoordinator(
    EndpointHost host,
    SimulationState state,
    Stats stats,
    ILogger<FloodCoordinator> logger)
{
    readonly object gate = new();
    Task? current;
    FloodStatus status = FloodStatus.Idle;

    // Struct assignment isn't atomic, but updates are frequent and reads are for
    // display only, so a brief torn read is harmless. The gate guards start/stop races.
    public FloodStatus Status => status;

    public bool TryStart(string kind, int count, int ratePerSecond, string? endpoint, out string error)
    {
        error = "";
        var isError = kind.Equals("error", StringComparison.OrdinalIgnoreCase);
        if (!isError && !kind.Equals("audit", StringComparison.OrdinalIgnoreCase))
        {
            error = "kind must be 'audit' or 'error'.";
            return false;
        }

        if (count <= 0)
        {
            error = "count must be greater than zero.";
            return false;
        }

        var target = ResolveEndpoint(endpoint);
        if (target is null)
        {
            error = "no endpoints are configured to flood.";
            return false;
        }

        lock (gate)
        {
            if (current is { IsCompleted: false })
            {
                error = "a flood is already running.";
                return false;
            }

            status = new FloodStatus(true, isError ? "error" : "audit", target, 0, count);
            current = Task.Run(() => RunAsync(isError, count, ratePerSecond, target));
        }

        return true;
    }

    string? ResolveEndpoint(string? requested)
    {
        if (!string.IsNullOrWhiteSpace(requested) && state.TryGet(requested, out _))
        {
            return requested;
        }

        return state.Endpoints.FirstOrDefault()?.Name;
    }

    async Task RunAsync(bool isError, int count, int ratePerSecond, string endpoint)
    {
        logger.LogInformation("Flood started: {Count} {Kind} message(s) to {Endpoint}",
            count, isError ? "error" : "audit", endpoint);

        var destination = host.QueueFor(endpoint);
        state.TryGet(endpoint, out var settings);
        var role = settings?.Role ?? Endpoints.EndpointRole.Generic;

        var sw = System.Diagnostics.Stopwatch.StartNew();
        var sent = 0;

        try
        {
            for (var i = 0; i < count; i++)
            {
                var options = new SendOptions();
                options.SetDestination(destination);
                options.SetHeader(FeederHeaders.ProcessMs, "0");
                // Explicit override either way: error floods always fail, audit
                // floods never do, regardless of the endpoint's error-rate dice.
                options.SetHeader(FeederHeaders.Fail, isError ? "true" : "false");

                await host.Sender.Send(MessageFactory.CreateFor(role, Random.Shared), options);
                sent++;
                stats.RecordSent(Stats.FloodBucket);
                status = new FloodStatus(true, isError ? "error" : "audit", endpoint, sent, count);

                if (ratePerSecond > 0)
                {
                    var due = TimeSpan.FromSeconds((double)sent / ratePerSecond);
                    var wait = due - sw.Elapsed;
                    if (wait > TimeSpan.Zero)
                    {
                        await Task.Delay(wait);
                    }
                }
            }

            logger.LogInformation("Flood finished: {Sent} message(s) in {Elapsed:n1}s", sent, sw.Elapsed.TotalSeconds);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Flood failed after {Sent} message(s)", sent);
        }
        finally
        {
            status = new FloodStatus(false, isError ? "error" : "audit", endpoint, sent, count);
        }
    }
}

public readonly record struct FloodStatus(bool Active, string Kind, string Endpoint, int Sent, int Target)
{
    public static FloodStatus Idle => new(false, "", "", 0, 0);
}
