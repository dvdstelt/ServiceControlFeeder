using NServiceBus;
using ServiceControlFeeder.Messages;
using ServiceControlFeeder.Simulation;

namespace ServiceControlFeeder.Endpoints;

/// <summary>
/// Drives the order flow: SubmitOrder starts the saga, which sends ProcessPayment
/// to Billing, then ShipOrder to Shipping, then SendInvoice to Billing, and
/// completes. Each step runs simulated work first, so saga steps can also fail
/// into the error queue. State changes are reported to ServiceControl via the
/// saga audit plugin and shown in ServicePulse / ServiceInsight.
/// </summary>
public sealed class OrderSaga(SimulatedWork work, RoleDirectory directory) :
    Saga<OrderSaga.OrderSagaData>,
    IAmStartedByMessages<SubmitOrder>,
    IHandleMessages<PaymentProcessed>,
    IHandleMessages<OrderShipped>
{
    protected override void ConfigureHowToFindSaga(SagaPropertyMapper<OrderSagaData> mapper)
    {
        mapper.MapSaga(saga => saga.OrderId)
            .ToMessage<SubmitOrder>(m => m.OrderId)
            .ToMessage<PaymentProcessed>(m => m.OrderId)
            .ToMessage<OrderShipped>(m => m.OrderId);
    }

    public async Task Handle(SubmitOrder message, IMessageHandlerContext context)
    {
        await work.Execute(context);

        Data.Customer = message.Customer;
        Data.Amount = message.Amount;
        Data.Status = "AwaitingPayment";

        if (!directory.TryGetQueue(EndpointRole.Billing, out var billing))
        {
            // No billing endpoint configured; nothing left to orchestrate.
            MarkAsComplete();
            return;
        }

        var options = new SendOptions();
        options.SetDestination(billing);
        await context.Send(new ProcessPayment { OrderId = Data.OrderId, Amount = Data.Amount }, options);
    }

    public async Task Handle(PaymentProcessed message, IMessageHandlerContext context)
    {
        await work.Execute(context);

        Data.Status = "AwaitingShipment";

        if (!directory.TryGetQueue(EndpointRole.Shipping, out var shipping))
        {
            MarkAsComplete();
            return;
        }

        var options = new SendOptions();
        options.SetDestination(shipping);
        await context.Send(new ShipOrder { OrderId = Data.OrderId, Address = $"{Random.Shared.Next(1, 999)} Main St" }, options);
    }

    public async Task Handle(OrderShipped message, IMessageHandlerContext context)
    {
        await work.Execute(context);

        Data.Status = "Completed";

        if (directory.TryGetQueue(EndpointRole.Billing, out var billing))
        {
            var options = new SendOptions();
            options.SetDestination(billing);
            await context.Send(new SendInvoice { OrderId = Data.OrderId, Amount = Data.Amount }, options);
        }

        MarkAsComplete();
    }

    public sealed class OrderSagaData : ContainSagaData
    {
        public Guid OrderId { get; set; }
        public string Customer { get; set; } = "";
        public decimal Amount { get; set; }
        public string Status { get; set; } = "";
    }
}
