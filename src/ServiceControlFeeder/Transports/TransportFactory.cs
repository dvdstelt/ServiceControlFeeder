using NServiceBus;
using NServiceBus.Transport;
using ServiceControlFeeder.Configuration;

namespace ServiceControlFeeder.Transports;

/// <summary>
/// Turns the configured transport name + connection details into an NServiceBus
/// <see cref="TransportDefinition"/>. RabbitMQ is the primary transport; the others
/// are wired up so switching is just a configuration change.
/// </summary>
public static class TransportFactory
{
    public static TransportKind ResolveKind(FeederConfig cfg)
    {
        if (!Enum.TryParse<TransportKind>(cfg.Transport, ignoreCase: true, out var kind))
        {
            throw new InvalidOperationException(
                $"Unknown transport '{cfg.Transport}'. Valid values: {string.Join(", ", Enum.GetNames<TransportKind>())}.");
        }

        return kind;
    }

    public static TransportDefinition Create(FeederConfig cfg)
    {
        var kind = ResolveKind(cfg);
        return kind switch
        {
            TransportKind.RabbitMQ => CreateRabbitMq(cfg.RabbitMq),
            TransportKind.SqlServer => CreateSqlServer(cfg.SqlServer),
            TransportKind.AzureServiceBus => CreateAzureServiceBus(cfg.AzureServiceBus),
            TransportKind.AmazonSQS => CreateAmazonSqs(cfg.AmazonSqs),
            TransportKind.AzureStorageQueues => CreateAzureStorageQueues(cfg.AzureStorageQueues),
            TransportKind.IBMMQ => CreateIbmMq(cfg.IbmMq),
            TransportKind.LearningTransport => CreateLearning(cfg.Learning),
            _ => throw new InvalidOperationException($"Transport '{kind}' is not supported.")
        };
    }

    static LearningTransport CreateLearning(LearningTransportConfig cfg)
    {
        // An explicit default beats the transport's own solution-directory
        // discovery, which throws when no .sln is found (this repo has none).
        var directory = string.IsNullOrWhiteSpace(cfg.StorageDirectory)
            ? Path.Combine(Environment.CurrentDirectory, ".learningtransport")
            : Path.GetFullPath(ExpandHomeAndEnvironment(cfg.StorageDirectory));

        return new LearningTransport { StorageDirectory = directory };
    }

    /// <summary>
    /// .NET treats "~" as a literal folder name; expand it (and %VAR% style
    /// environment variables) so paths like "~/.servicecontrol-dev" land in the
    /// user's home directory instead of a folder called "~" next to the binary.
    /// </summary>
    static string ExpandHomeAndEnvironment(string path)
    {
        path = Environment.ExpandEnvironmentVariables(path);

        if (path == "~")
        {
            return Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        }

        if (path.StartsWith("~/", StringComparison.Ordinal) ||
            path.StartsWith(@"~\", StringComparison.Ordinal))
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), path[2..]);
        }

        return path;
    }

    static RabbitMQTransport CreateRabbitMq(RabbitMqConfig cfg)
    {
        Require(cfg.ConnectionString, "Feeder:RabbitMq:ConnectionString");

        var queueType = Enum.TryParse<QueueType>(cfg.QueueType, ignoreCase: true, out var qt)
            ? qt
            : QueueType.Quorum;

        var topology = cfg.RoutingTopology.Equals("Direct", StringComparison.OrdinalIgnoreCase)
            ? RoutingTopology.Direct(queueType)
            : RoutingTopology.Conventional(queueType);

        var transport = new RabbitMQTransport(topology, cfg.ConnectionString);

        if (!string.IsNullOrWhiteSpace(cfg.ManagementApiUrl))
        {
            transport.ManagementApiConfiguration =
                !string.IsNullOrWhiteSpace(cfg.ManagementApiUserName)
                    ? new ManagementApiConfiguration(cfg.ManagementApiUrl, cfg.ManagementApiUserName, cfg.ManagementApiPassword)
                    : new ManagementApiConfiguration(cfg.ManagementApiUrl);
        }

        return transport;
    }

    static SqlServerTransport CreateSqlServer(ConnectionStringConfig cfg)
    {
        Require(cfg.ConnectionString, "Feeder:SqlServer:ConnectionString");
        return new SqlServerTransport(cfg.ConnectionString);
    }

    static AzureServiceBusTransport CreateAzureServiceBus(ConnectionStringConfig cfg)
    {
        Require(cfg.ConnectionString, "Feeder:AzureServiceBus:ConnectionString");
        return new AzureServiceBusTransport(cfg.ConnectionString, TopicTopology.Default);
    }

    static SqsTransport CreateAmazonSqs(AmazonSqsConfig cfg)
    {
        // Credentials and region come from the standard AWS environment
        // (AWS_ACCESS_KEY_ID / AWS_SECRET_ACCESS_KEY / AWS_REGION).
        var transport = new SqsTransport();
        if (!string.IsNullOrWhiteSpace(cfg.QueueNamePrefix))
        {
            transport.QueueNamePrefix = cfg.QueueNamePrefix;
        }

        return transport;
    }

    static AzureStorageQueueTransport CreateAzureStorageQueues(ConnectionStringConfig cfg)
    {
        Require(cfg.ConnectionString, "Feeder:AzureStorageQueues:ConnectionString");
        return new AzureStorageQueueTransport(cfg.ConnectionString);
    }

    static NServiceBus.Transport.IBMMQ.IBMMQTransport CreateIbmMq(IbmMqConfig cfg)
    {
        Require(cfg.Host, "Feeder:IbmMq:Host");

        var transport = new NServiceBus.Transport.IBMMQ.IBMMQTransport
        {
            Host = cfg.Host,
            Port = cfg.Port
        };

        if (!string.IsNullOrWhiteSpace(cfg.QueueManagerName))
        {
            transport.QueueManagerName = cfg.QueueManagerName;
        }

        if (!string.IsNullOrWhiteSpace(cfg.Channel))
        {
            transport.Channel = cfg.Channel;
        }

        if (!string.IsNullOrWhiteSpace(cfg.User))
        {
            transport.User = cfg.User;
            transport.Password = cfg.Password;
        }

        return transport;
    }

    static void Require(string value, string key)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new InvalidOperationException($"Configuration '{key}' is required for the selected transport.");
        }
    }
}
