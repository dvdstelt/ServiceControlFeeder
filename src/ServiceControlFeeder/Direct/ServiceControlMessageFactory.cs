using System.Reflection;
using System.Text.Json;
using NServiceBus;
using NServiceBus.Faults;
using NServiceBus.Transport;
using ServiceControlFeeder.Endpoints;
using ServiceControlFeeder.Hosting;
using ServiceControlFeeder.Simulation;

namespace ServiceControlFeeder.Direct;

/// <summary>
/// Builds transport messages that carry the same headers ServiceControl would have
/// received had a real endpoint processed and audited (or failed) the message. This is
/// what makes it possible to write straight to the audit or error queue: ServiceControl
/// only ever sees headers, so a message assembled here is indistinguishable from one
/// produced by an endpoint.
/// </summary>
public sealed class ServiceControlMessageFactory
{
    // Host identity is what ServiceControl uses to group endpoint instances. One id
    // per factory means a direct write shows up as a single instance of the endpoint.
    static readonly string HostId = Guid.NewGuid().ToString("N");
    static readonly string Machine = Environment.MachineName;
    static readonly string Version = ResolveNServiceBusVersion();

    readonly string processingQueue;
    readonly string originatingQueue;
    readonly EndpointRole role;
    readonly int processingTimeMs;
    readonly int processingJitterMs;
    readonly int criticalTimeMs;

    // Thrown once up front so every message carries a real stack trace. Reusing the
    // same five templates is deliberate: ServicePulse groups failures by exception
    // type plus stack trace, so a flood lands in five groups instead of thousands.
    readonly Exception[] failures;

    public ServiceControlMessageFactory(
        string processingQueue,
        string originatingQueue,
        EndpointRole role,
        int processingTimeMs,
        int processingJitterMs,
        int criticalTimeMs)
    {
        this.processingQueue = processingQueue;
        this.originatingQueue = originatingQueue;
        this.role = role;
        this.processingTimeMs = Math.Max(0, processingTimeMs);
        this.processingJitterMs = Math.Max(0, processingJitterMs);
        this.criticalTimeMs = Math.Max(0, criticalTimeMs);
        failures = CaptureFailures(processingQueue);
    }

    /// <summary>An audited message: processed successfully, on its way to the audit queue.</summary>
    public OutgoingMessage CreateAudit()
    {
        var processing = TimeSpan.FromMilliseconds(Jitter(processingTimeMs));
        var ended = DateTimeOffset.UtcNow;
        var started = ended - processing;
        var sent = started - TimeSpan.FromMilliseconds(criticalTimeMs);

        var headers = CreateHeaders(sent, out var body);
        headers[Headers.ProcessingStarted] = DateTimeOffsetHelper.ToWireFormattedString(started);
        headers[Headers.ProcessingEnded] = DateTimeOffsetHelper.ToWireFormattedString(ended);

        return new OutgoingMessage(headers[Headers.MessageId], headers, body);
    }

    /// <summary>A failed message, shaped the way the error queue expects it.</summary>
    public OutgoingMessage CreateError()
    {
        var failedAt = DateTimeOffset.UtcNow;
        var started = failedAt - TimeSpan.FromMilliseconds(Jitter(processingTimeMs));
        var sent = started - TimeSpan.FromMilliseconds(criticalTimeMs);

        var headers = CreateHeaders(sent, out var body);
        headers[Headers.ProcessingStarted] = DateTimeOffsetHelper.ToWireFormattedString(started);
        headers[Headers.ProcessingEnded] = DateTimeOffsetHelper.ToWireFormattedString(failedAt);

        var failure = failures[Random.Shared.Next(failures.Length)];

        // FailedQ is the queue ServicePulse retries to, so it has to be the real
        // endpoint queue: retrying a directly written failure then works for real.
        headers[FaultsHeaderKeys.FailedQ] = processingQueue;
        headers[FaultsHeaderKeys.TimeOfFailure] = DateTimeOffsetHelper.ToWireFormattedString(failedAt);
        headers[FaultsHeaderKeys.ExceptionType] = failure.GetType().FullName!;
        headers[FaultsHeaderKeys.Message] = failure.Message;
        headers[FaultsHeaderKeys.Source] = failure.Source ?? "";
        headers[FaultsHeaderKeys.StackTrace] = failure.StackTrace ?? "";
        headers[FaultsHeaderKeys.HelpLink] = "";

        return new OutgoingMessage(headers[Headers.MessageId], headers, body);
    }

    Dictionary<string, string> CreateHeaders(DateTimeOffset sent, out ReadOnlyMemory<byte> body)
    {
        var message = MessageFactory.CreateFor(role, Random.Shared);
        body = JsonSerializer.SerializeToUtf8Bytes(message, message.GetType());

        var messageId = Guid.NewGuid().ToString();

        return new Dictionary<string, string>
        {
            [Headers.MessageId] = messageId,
            [Headers.CorrelationId] = messageId,
            [Headers.ConversationId] = Guid.NewGuid().ToString(),
            [Headers.MessageIntent] = nameof(MessageIntent.Send),
            [Headers.EnclosedMessageTypes] = message.GetType().AssemblyQualifiedName!,
            [Headers.ContentType] = "application/json",
            [Headers.NServiceBusVersion] = Version,
            [Headers.TimeSent] = DateTimeOffsetHelper.ToWireFormattedString(sent),
            [Headers.ReplyToAddress] = originatingQueue,
            [Headers.OriginatingAddress] = originatingQueue,
            [Headers.OriginatingEndpoint] = originatingQueue,
            [Headers.OriginatingMachine] = Machine,
            [Headers.OriginatingHostId] = HostId,
            [Headers.ProcessingEndpoint] = processingQueue,
            [Headers.ProcessingMachine] = Machine,
            [Headers.HostId] = HostId,
            [Headers.HostDisplayName] = processingQueue
        };
    }

    int Jitter(int ms) => processingJitterMs > 0
        ? Math.Max(0, ms + Random.Shared.Next(-processingJitterMs, processingJitterMs + 1))
        : ms;

    /// <summary>
    /// The NServiceBus.Version header holds the major.minor.patch of NServiceBus.Core.
    /// Its assembly version is pinned to the major, so read the informational version
    /// instead and drop the "+commit" suffix.
    /// </summary>
    static string ResolveNServiceBusVersion()
    {
        var informational = typeof(Headers).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;

        if (string.IsNullOrWhiteSpace(informational))
        {
            return typeof(Headers).Assembly.GetName().Version?.ToString(3) ?? "10.0.0";
        }

        var plus = informational.IndexOf('+');
        return plus < 0 ? informational : informational[..plus];
    }

    static Exception[] CaptureFailures(string endpointName)
    {
        var captured = new Exception[SimulatedExceptions.Count];
        for (var i = 0; i < captured.Length; i++)
        {
            try
            {
                throw SimulatedExceptions.Create(i, endpointName);
            }
            catch (Exception ex)
            {
                // Throwing is the only way to get a genuine stack trace on the instance.
                captured[i] = ex;
            }
        }

        return captured;
    }
}
