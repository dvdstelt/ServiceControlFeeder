namespace ServiceControlFeeder.Configuration;

/// <summary>
/// Strongly-typed view over the "Feeder" configuration section. Everything the
/// tool needs to connect to a transport and feed ServiceControl lives here.
/// </summary>
public sealed class FeederConfig
{
    public const string SectionName = "Feeder";

    /// <summary>Which transport to use. See <see cref="Transports.TransportKind"/>.</summary>
    public string Transport { get; set; } = "RabbitMQ";

    /// <summary>Prefix applied to every simulated endpoint queue, e.g. "Feeder.Sales".</summary>
    public string EndpointPrefix { get; set; } = "Feeder.";

    public QueuesConfig Queues { get; set; } = new();

    /// <summary>How often each endpoint reports metrics to the monitoring instance.</summary>
    public int MetricsIntervalSeconds { get; set; } = 1;

    /// <summary>Concurrency per simulated endpoint.</summary>
    public int MaxConcurrency { get; set; } = 8;

    public LicenseConfig License { get; set; } = new();

    public RabbitMqConfig RabbitMq { get; set; } = new();
    public ConnectionStringConfig SqlServer { get; set; } = new();
    public ConnectionStringConfig AzureServiceBus { get; set; } = new();
    public ConnectionStringConfig AzureStorageQueues { get; set; } = new();
    public AmazonSqsConfig AmazonSqs { get; set; } = new();
    public IbmMqConfig IbmMq { get; set; } = new();
    public LearningTransportConfig Learning { get; set; } = new();

    public List<EndpointConfig> Endpoints { get; set; } = new();
}

public sealed class QueuesConfig
{
    public string Audit { get; set; } = "audit";
    public string Error { get; set; } = "error";
    public string Monitoring { get; set; } = "Particular.Monitoring";

    /// <summary>The main ServiceControl (error instance) input queue; receives saga audit data.</summary>
    public string ServiceControl { get; set; } = "Particular.ServiceControl";
}

public sealed class LicenseConfig
{
    /// <summary>Path to a license.xml file. Takes precedence over <see cref="EnvVar"/> when set.</summary>
    public string Path { get; set; } = "";

    /// <summary>Environment variable holding the license XML text. Default: NSB_LICENSE.</summary>
    public string EnvVar { get; set; } = "NSB_LICENSE";
}

public sealed class RabbitMqConfig
{
    public string ConnectionString { get; set; } = "";

    /// <summary>Conventional or Direct. ServiceControl uses Conventional.</summary>
    public string RoutingTopology { get; set; } = "Conventional";

    /// <summary>Quorum or Classic. Match what ServiceControl created its queues with.</summary>
    public string QueueType { get; set; } = "Quorum";

    /// <summary>
    /// The RabbitMQ transport (v11+) verifies the broker through the management API.
    /// Set this explicitly (e.g. http://192.168.1.20:15672) because the value it
    /// otherwise infers from the connection string reuses the AMQP port and fails.
    /// Leave blank to let the transport infer it.
    /// </summary>
    public string ManagementApiUrl { get; set; } = "";

    public string ManagementApiUserName { get; set; } = "";
    public string ManagementApiPassword { get; set; } = "";
}

public sealed class ConnectionStringConfig
{
    public string ConnectionString { get; set; } = "";
}

public sealed class AmazonSqsConfig
{
    /// <summary>Optional prefix so feeder queues don't collide with real ones.</summary>
    public string QueueNamePrefix { get; set; } = "";
}

public sealed class LearningTransportConfig
{
    /// <summary>
    /// Folder where the learning transport stores its message files (one
    /// subfolder per queue). Empty defaults to ".learningtransport" under the
    /// current working directory.
    /// </summary>
    public string StorageDirectory { get; set; } = "";
}

public sealed class IbmMqConfig
{
    public string Host { get; set; } = "";
    public int Port { get; set; } = 1414;

    /// <summary>Empty uses the default local queue manager.</summary>
    public string QueueManagerName { get; set; } = "";

    public string Channel { get; set; } = "";
    public string User { get; set; } = "";
    public string Password { get; set; } = "";
}

/// <summary>Initial knobs for one simulated endpoint, read from configuration at startup.</summary>
public sealed class EndpointConfig
{
    public string Name { get; set; } = "";

    /// <summary>
    /// Sales, Billing, Shipping, Reporting or Generic. Determines the handlers and
    /// flow participation. When blank, the role is inferred from the name (an
    /// endpoint named "Sales" gets the Sales role), falling back to Generic.
    /// </summary>
    public string Role { get; set; } = "";

    public double MessagesPerSecond { get; set; } = 1;

    /// <summary>
    /// Number of competing instances of this endpoint (same queue, separate metrics
    /// instance id each), so ServicePulse shows multiple instances. Throughput is
    /// unaffected: the configured rate is shared across instances.
    /// </summary>
    public int Instances { get; set; } = 1;

    public int ProcessingTimeMs { get; set; } = 50;
    public int ProcessingJitterMs { get; set; } = 25;
    public int CriticalTimeMs { get; set; }
    public double ErrorRatePercent { get; set; } = 2;
    public bool Enabled { get; set; } = true;
}
