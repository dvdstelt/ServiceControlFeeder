namespace ServiceControlFeeder.Simulation;

// A spread of distinct exception types so ServicePulse builds multiple failed-message
// groups (it groups by exception type and stack trace), each accumulating several
// messages that can be retried as a group.

public sealed class PaymentDeclinedException(string message) : Exception(message);

public sealed class InventoryShortageException(string message) : Exception(message);

public sealed class InvalidOrderException(string message) : Exception(message);

public sealed class DownstreamServiceTimeoutException(string message) : Exception(message);

public sealed class DatabaseDeadlockException(string message) : Exception(message);

public static class SimulatedExceptions
{
    /// <summary>Number of distinct simulated failures, i.e. the number of ServicePulse groups.</summary>
    public const int Count = 5;

    /// <summary>Returns one of the simulated exception types, picked at random.</summary>
    public static Exception CreateRandom(string endpointName) => Create(Random.Shared.Next(Count), endpointName);

    /// <summary>Returns the simulated exception with the given index (0..<see cref="Count"/>-1).</summary>
    public static Exception Create(int index, string endpointName) => index switch
    {
        0 => new PaymentDeclinedException($"Payment was declined by the payment provider while '{endpointName}' was processing the order."),
        1 => new InventoryShortageException($"Insufficient inventory available; '{endpointName}' could not reserve the requested items."),
        2 => new InvalidOrderException($"Order validation failed in '{endpointName}': the order contains invalid or missing data."),
        3 => new DownstreamServiceTimeoutException($"A downstream service did not respond within the allotted time while '{endpointName}' was processing."),
        _ => new DatabaseDeadlockException($"Transaction in '{endpointName}' was chosen as a deadlock victim and rolled back.")
    };
}
