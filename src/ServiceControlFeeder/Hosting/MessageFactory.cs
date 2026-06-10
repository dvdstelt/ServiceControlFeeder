using ServiceControlFeeder.Endpoints;
using ServiceControlFeeder.Messages;

namespace ServiceControlFeeder.Hosting;

/// <summary>Creates messages appropriate for an endpoint's role.</summary>
public static class MessageFactory
{
    /// <summary>
    /// The message the load generator sends to an endpoint of the given role.
    /// Sales gets SubmitOrder, which starts the OrderSaga and drives the whole
    /// conversation across Billing and Shipping.
    /// </summary>
    public static object CreateFor(EndpointRole role, Random random) => role switch
    {
        EndpointRole.Sales => NewOrder(random),
        EndpointRole.Billing => random.Next(2) == 0
            ? new ProcessPayment { OrderId = Guid.NewGuid(), Amount = random.Next(10, 5000) }
            : new SendInvoice { OrderId = Guid.NewGuid(), Amount = random.Next(10, 5000) },
        EndpointRole.Shipping => new ShipOrder { OrderId = Guid.NewGuid(), Address = random.Next(1, 999) + " Main St" },
        EndpointRole.Reporting => new GenerateReport { ReportId = Guid.NewGuid(), Kind = "Daily" },
        _ => CreateRandom(random)
    };

    /// <summary>A random command, used by Generic endpoints and flood mode.</summary>
    public static object CreateRandom(Random random)
    {
        var orderId = Guid.NewGuid();
        return random.Next(5) switch
        {
            0 => NewOrder(random),
            1 => new ProcessPayment { OrderId = orderId, Amount = random.Next(10, 5000) },
            2 => new ShipOrder { OrderId = orderId, Address = random.Next(1, 999) + " Main St" },
            3 => new SendInvoice { OrderId = orderId, Amount = random.Next(10, 5000) },
            _ => new GenerateReport { ReportId = Guid.NewGuid(), Kind = "Daily" }
        };
    }

    static SubmitOrder NewOrder(Random random) => new()
    {
        OrderId = Guid.NewGuid(),
        Customer = "Customer-" + random.Next(1000),
        Amount = random.Next(10, 5000)
    };
}
