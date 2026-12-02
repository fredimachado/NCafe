using MediatR;
using Microsoft.AspNetCore.SignalR;
using NCafe.Barista.Api.Hubs;
using NCafe.Barista.Domain.Commands;
using NCafe.Barista.Domain.Messages;
using NCafe.Shared.Hubs;

namespace NCafe.Barista.Api.Messaging;

public sealed class OrderPlacedSubscriber(IMediator mediator, IHubContext<OrderHub> hubContext)
{
    public async Task Handle(OrderPlacedMessage message)
    {
        var result = await mediator.Send(new PlaceOrder(
            message.Id,
            message.OrderItems.Select(i => new NCafe.Barista.Domain.Commands.OrderItem(i.ProductId, i.Name, i.Quantity, i.Price)).ToArray(),
            message.CustomerName));

        if (result is not PlaceOrderResult.Placed placed)
        {
            return;
        }

        await hubContext.Clients.All.SendAsync(
            "ReceiveOrder",
            new Order(message.Id,
                message.OrderItems.Select(i => new NCafe.Shared.Hubs.OrderItem(i.Name, i.Quantity)).ToArray(),
                message.CustomerName,
                DateTimeOffset.UtcNow,
                placed.Version));
    }
}
