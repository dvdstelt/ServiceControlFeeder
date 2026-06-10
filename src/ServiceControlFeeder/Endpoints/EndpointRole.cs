namespace ServiceControlFeeder.Endpoints;

/// <summary>
/// Determines which handlers (and saga) run on a simulated endpoint and which
/// message types the load generator targets at it.
/// </summary>
public enum EndpointRole
{
    /// <summary>Handles every feeder command with no follow-up sends.</summary>
    Generic,

    /// <summary>Runs the OrderSaga; receives SubmitOrder and the saga replies.</summary>
    Sales,

    /// <summary>Handles ProcessPayment (replying PaymentProcessed) and SendInvoice.</summary>
    Billing,

    /// <summary>Handles ShipOrder (replying OrderShipped).</summary>
    Shipping,

    /// <summary>Handles GenerateReport.</summary>
    Reporting
}

public static class EndpointRoles
{
    /// <summary>Explicit role wins; otherwise infer from the endpoint name; otherwise Generic.</summary>
    public static EndpointRole Resolve(string role, string name)
    {
        if (Enum.TryParse<EndpointRole>(role, ignoreCase: true, out var explicitRole))
        {
            return explicitRole;
        }

        return Enum.TryParse<EndpointRole>(name, ignoreCase: true, out var byName)
            ? byName
            : EndpointRole.Generic;
    }
}

/// <summary>
/// Maps roles to queue names so the saga knows where to send the next step in the
/// flow. Built once at startup from the configured endpoints.
/// </summary>
public sealed class RoleDirectory
{
    readonly Dictionary<EndpointRole, string> queues = new();

    public void Register(EndpointRole role, string queueName)
    {
        // First endpoint with a role wins; duplicates are allowed but only one
        // receives the saga's traffic.
        queues.TryAdd(role, queueName);
    }

    public bool TryGetQueue(EndpointRole role, out string queueName) =>
        queues.TryGetValue(role, out queueName!);
}
