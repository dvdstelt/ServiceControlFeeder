namespace ServiceControlFeeder.Flood;

/// <summary>Parsed command-line options for headless flood mode.</summary>
public sealed class FloodOptions
{
    public required string Kind { get; init; } // "audit" or "error"
    public int Count { get; init; } = 100_000;
    public int Rate { get; init; }             // messages/sec, 0 = unbounded
    public int? Concurrency { get; init; }      // processing concurrency override

    /// <summary>
    /// --direct writes the messages straight to the audit or error queue instead of
    /// routing them through an endpoint. No endpoints are started and nothing is
    /// processed, so a large count completes in a fraction of the time.
    /// </summary>
    public bool Direct { get; init; }

    /// <summary>Returns null when the args do not request flood mode.</summary>
    public static FloodOptions? Parse(string[] args)
    {
        var index = Array.FindIndex(args, a => a.Equals("--flood", StringComparison.OrdinalIgnoreCase));
        if (index < 0)
        {
            return null;
        }

        var kind = index + 1 < args.Length ? args[index + 1].ToLowerInvariant() : "audit";
        if (kind is not ("audit" or "error"))
        {
            kind = "audit";
        }

        return new FloodOptions
        {
            Kind = kind,
            Count = GetInt(args, "--count") ?? 100_000,
            Rate = GetInt(args, "--rate") ?? 0,
            Concurrency = GetInt(args, "--concurrency"),
            Direct = args.Any(a => a.Equals("--direct", StringComparison.OrdinalIgnoreCase))
        };
    }

    static int? GetInt(string[] args, string name)
    {
        var i = Array.FindIndex(args, a => a.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (i >= 0 && i + 1 < args.Length && int.TryParse(args[i + 1], out var value))
        {
            return value;
        }

        return null;
    }
}
