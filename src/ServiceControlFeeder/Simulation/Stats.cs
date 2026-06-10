using System.Collections.Concurrent;

namespace ServiceControlFeeder.Simulation;

/// <summary>Running totals per endpoint, plus a dedicated bucket for flood runs.</summary>
public sealed class Stats
{
    public const string FloodBucket = "__flood__";

    readonly ConcurrentDictionary<string, Counters> map = new();

    public Counters For(string name) => map.GetOrAdd(name, _ => new Counters());

    public IReadOnlyCollection<string> Names => map.Keys.ToArray();

    public void RecordSent(string name) => Interlocked.Increment(ref For(name).Sent);
    public void RecordProcessed(string name) => Interlocked.Increment(ref For(name).Processed);
    public void RecordFailed(string name) => Interlocked.Increment(ref For(name).Failed);
}

public sealed class Counters
{
    public long Sent;
    public long Processed;
    public long Failed;

    public CountersSnapshot Snapshot() => new(
        Interlocked.Read(ref Sent),
        Interlocked.Read(ref Processed),
        Interlocked.Read(ref Failed));
}

public readonly record struct CountersSnapshot(long Sent, long Processed, long Failed);
