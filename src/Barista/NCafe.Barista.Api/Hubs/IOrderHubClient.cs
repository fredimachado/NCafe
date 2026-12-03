using NCafe.Shared.Hubs;

namespace NCafe.Barista.Api.Hubs;

// Barista screens subscribe to these method names. OrderHubWireTests pins the wire contract.
public interface IOrderHubClient
{
    Task ReceiveOrder(Order order);
    Task OrderCanceled(CanceledOrder order);
    Task OrderStarted(Order order);
    Task OrderCompleted(CompletedOrder order);
}
