namespace ServiceControlFeeder.Simulation;

/// <summary>
/// Registered once per simulated endpoint container so a handler instance knows
/// which endpoint it is running inside.
/// </summary>
public sealed class EndpointIdentity(string name)
{
    /// <summary>Logical endpoint name, e.g. "Sales" (without the queue prefix).</summary>
    public string Name { get; } = name;
}
