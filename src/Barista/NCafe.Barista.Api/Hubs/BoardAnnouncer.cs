using Microsoft.AspNetCore.SignalR;
using NCafe.Barista.Domain.Commands;
using NCafe.Shared.Hubs;

namespace NCafe.Barista.Api.Hubs;

// The HTTP write has succeeded. Screens that miss its broadcast catch up on their next GET.
public sealed class BoardAnnouncer(IHubContext<OrderHub, IOrderHubClient> hub, ILogger<BoardAnnouncer> logger)
{
    public Task Started(StartOrderResult result) =>
        result.Appended
            ? Send(result.Ticket.Id, clients => clients.OrderStarted(result.Ticket.ToHubOrder()))
            : Task.CompletedTask;

    public Task Completed(Guid orderId, CompleteOrderResult result) =>
        result.Appended
            ? Send(orderId, clients => clients.OrderCompleted(new CompletedOrder(orderId, result.Version)))
            : Task.CompletedTask;

    private async Task Send(Guid orderId, Func<IOrderHubClient, Task> send)
    {
        try
        {
            await send(hub.Clients.All);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not broadcast the update for saved order {OrderId}. Screens catch up at their next GET.", orderId);
        }
    }
}
