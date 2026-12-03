using MediatR;
using Microsoft.AspNetCore.SignalR;
using NCafe.Barista.Api.Hubs;
using NCafe.Barista.Domain.Commands;
using NCafe.Barista.Domain.Messages;
using NCafe.Shared.Hubs;

namespace NCafe.Barista.Api.Messaging;

public sealed class CashierMessagesSubscriber(IMediator mediator, IHubContext<OrderHub, IOrderHubClient> hub)
{
    public async Task Handle(OrderPlacedMessage message)
    {
        var result = await mediator.Send(new PlaceOrder(
            message.Id,
            message.OrderItems.Select(i => new NCafe.Barista.Domain.Commands.OrderItem(i.ProductId, i.Name, i.Quantity, i.Price)).ToArray(),
            message.CustomerName));

        if (result is PlaceOrderResult.Placed placed)
        {
            await hub.Clients.All.ReceiveOrder(placed.Ticket.ToHubOrder());
        }
    }

    public async Task Handle(OrderRemakeRequestedMessage message)
    {
        if (await mediator.Send(new RemakeOrder(message.Id, message.Remake, message.RequestedAt)) is RemakeOrderResult.Reopened reopened)
        {
            await hub.Clients.All.ReceiveOrder(reopened.Ticket.ToHubOrder());
        }
    }

    public async Task Handle(OrderCanceledMessage message)
    {
        var result = await mediator.Send(new CancelOrder(message.Id, message.CanceledAt));
        if (result is CancelOrderResult.CanceledBeforePlaced)
        {
            return;
        }

        // A retry must broadcast again if the first send failed after saving the cancel.
        await hub.Clients.All.OrderCanceled(new CanceledOrder(message.Id));
    }
}
