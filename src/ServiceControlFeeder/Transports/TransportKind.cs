namespace ServiceControlFeeder.Transports;

/// <summary>The transports the feeder knows how to construct.</summary>
public enum TransportKind
{
    RabbitMQ,
    SqlServer,
    AzureServiceBus,
    AmazonSQS,
    AzureStorageQueues,
    IBMMQ,
    LearningTransport
}
