using NServiceBus;
using ServiceControlFeeder.Messages;
using ServiceControlFeeder.Simulation;

namespace ServiceControlFeeder.Endpoints;

// One handler class per role. Which classes are active on an endpoint is decided
// by FeederEndpointBuilder through assembly-scanner exclusions, since all
// endpoints share this assembly.
//
// Replies are only sent when the incoming message carries a reply-to address:
// messages originated by the send-only load generator have none, while messages
// sent by the OrderSaga do, so replies flow back to the saga.

public sealed class ProcessPaymentHandler(SimulatedWork work) : IHandleMessages<ProcessPayment>
{
    public async Task Handle(ProcessPayment message, IMessageHandlerContext context)
    {
        await work.Execute(context);

        if (context.MessageHeaders.ContainsKey(Headers.ReplyToAddress))
        {
            await context.Reply(new PaymentProcessed { OrderId = message.OrderId });
        }
    }
}

public sealed class SendInvoiceHandler(SimulatedWork work) : IHandleMessages<SendInvoice>
{
    public Task Handle(SendInvoice message, IMessageHandlerContext context) => work.Execute(context);
}

public sealed class ShipOrderHandler(SimulatedWork work) : IHandleMessages<ShipOrder>
{
    public async Task Handle(ShipOrder message, IMessageHandlerContext context)
    {
        await work.Execute(context);

        if (context.MessageHeaders.ContainsKey(Headers.ReplyToAddress))
        {
            await context.Reply(new OrderShipped { OrderId = message.OrderId });
        }
    }
}

public sealed class GenerateReportHandler(SimulatedWork work) : IHandleMessages<GenerateReport>
{
    public Task Handle(GenerateReport message, IMessageHandlerContext context) => work.Execute(context);
}

/// <summary>
/// Active on Generic-role endpoints (including the flood endpoint): handles every
/// feeder command with no follow-up sends.
/// </summary>
public sealed class GenericFeederHandler(SimulatedWork work) :
    IHandleMessages<SubmitOrder>,
    IHandleMessages<ProcessPayment>,
    IHandleMessages<ShipOrder>,
    IHandleMessages<SendInvoice>,
    IHandleMessages<GenerateReport>
{
    public Task Handle(SubmitOrder message, IMessageHandlerContext context) => work.Execute(context);
    public Task Handle(ProcessPayment message, IMessageHandlerContext context) => work.Execute(context);
    public Task Handle(ShipOrder message, IMessageHandlerContext context) => work.Execute(context);
    public Task Handle(SendInvoice message, IMessageHandlerContext context) => work.Execute(context);
    public Task Handle(GenerateReport message, IMessageHandlerContext context) => work.Execute(context);
}
