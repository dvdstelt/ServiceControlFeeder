using NServiceBus;

namespace ServiceControlFeeder.Messages;

// The order flow: SubmitOrder starts the OrderSaga on the Sales endpoint, which
// drives ProcessPayment -> Billing, ShipOrder -> Shipping and SendInvoice -> Billing.
// Replies flow back to the saga. Because every follow-up is sent from within a
// handler context, all messages of one order share a ConversationId, so the flow
// is visible in ServicePulse.

public sealed class SubmitOrder : ICommand
{
    public Guid OrderId { get; set; }
    public string Customer { get; set; } = "";
    public decimal Amount { get; set; }
}

public sealed class ProcessPayment : ICommand
{
    public Guid OrderId { get; set; }
    public decimal Amount { get; set; }
}

public sealed class PaymentProcessed : IMessage
{
    public Guid OrderId { get; set; }
}

public sealed class ShipOrder : ICommand
{
    public Guid OrderId { get; set; }
    public string Address { get; set; } = "";
}

public sealed class OrderShipped : IMessage
{
    public Guid OrderId { get; set; }
}

public sealed class SendInvoice : ICommand
{
    public Guid OrderId { get; set; }
    public decimal Amount { get; set; }
}

public sealed class GenerateReport : ICommand
{
    public Guid ReportId { get; set; }
    public string Kind { get; set; } = "";
}

/// <summary>Header constants used to override handler behaviour (used by flood mode).</summary>
public static class FeederHeaders
{
    /// <summary>How long (ms) the handler should spend "processing". Overrides the endpoint setting.</summary>
    public const string ProcessMs = "Feeder.ProcessMs";

    /// <summary>When "true", the handler always throws; when "false", it never throws. Overrides the error-rate dice.</summary>
    public const string Fail = "Feeder.Fail";
}
