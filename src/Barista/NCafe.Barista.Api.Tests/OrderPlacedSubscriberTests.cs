using FakeItEasy;
using MediatR;
using Microsoft.AspNetCore.SignalR;
using NCafe.Barista.Api.Hubs;
using NCafe.Barista.Api.Messaging;
using NCafe.Barista.Domain.Commands;
using NCafe.Barista.Domain.Messages;
using OrderItem = NCafe.Barista.Domain.Messages.OrderItem;

namespace NCafe.Barista.Api.Tests;

public sealed class OrderPlacedSubscriberTests
{
    [Fact]
    public async Task DuplicateDelivery_NotifiesOnce()
    {
        var message = new OrderPlacedMessage(Guid.NewGuid(), [new OrderItem(Guid.NewGuid(), "Cappuccino", 1, 3.99m)], "John Doe");
        var mediator = A.Fake<IMediator>();
        A.CallTo(() => mediator.Send(A<PlaceOrder>._, CancellationToken.None))
            .ReturnsNextFromSequence(Task.FromResult(PlaceOrderResult.Placed), Task.FromResult(PlaceOrderResult.AlreadyPlaced));
        var hubContext = A.Fake<IHubContext<OrderHub>>();
        var clients = A.Fake<IClientProxy>();
        A.CallTo(() => hubContext.Clients.All).Returns(clients);
        var subscriber = new OrderPlacedSubscriber(mediator, hubContext);
        var receiveOrder = A.CallTo(() => clients.SendCoreAsync("ReceiveOrder", A<object?[]>._, CancellationToken.None));

        await subscriber.Handle(message);
        receiveOrder.MustHaveHappenedOnceExactly();

        await subscriber.Handle(message);
        receiveOrder.MustHaveHappenedOnceExactly();
    }
}
