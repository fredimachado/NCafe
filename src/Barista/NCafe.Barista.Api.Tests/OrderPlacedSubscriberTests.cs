using FakeItEasy;
using MediatR;
using Microsoft.AspNetCore.SignalR;
using NCafe.Barista.Api.Hubs;
using NCafe.Barista.Api.Messaging;
using NCafe.Barista.Domain.Commands;
using NCafe.Barista.Domain.Messages;
using Order = NCafe.Shared.Hubs.Order;
using OrderItem = NCafe.Barista.Domain.Messages.OrderItem;

namespace NCafe.Barista.Api.Tests;

public sealed class OrderPlacedSubscriberTests
{
    private readonly IMediator _mediator = A.Fake<IMediator>();
    private readonly IClientProxy _clients = A.Fake<IClientProxy>();
    private readonly OrderPlacedSubscriber _subscriber;

    public OrderPlacedSubscriberTests()
    {
        var hubContext = A.Fake<IHubContext<OrderHub>>();
        A.CallTo(() => hubContext.Clients.All).Returns(_clients);
        _subscriber = new OrderPlacedSubscriber(_mediator, hubContext);
    }

    [Fact]
    public async Task NotifiesWithThePlacedVersion()
    {
        A.CallTo(() => _mediator.Send(A<PlaceOrder>._, CancellationToken.None))
            .Returns<PlaceOrderResult>(new PlaceOrderResult.Placed(7));

        await _subscriber.Handle(NewMessage());

        A.CallTo(() => _clients.SendCoreAsync("ReceiveOrder",
                A<object?[]>.That.Matches(args => ((Order)args[0]!).Version == 7), CancellationToken.None))
            .MustHaveHappenedOnceExactly();
    }

    [Fact]
    public async Task DuplicateDelivery_NotifiesOnce()
    {
        var message = NewMessage();
        A.CallTo(() => _mediator.Send(A<PlaceOrder>._, CancellationToken.None))
            .ReturnsNextFromSequence<PlaceOrderResult>(new PlaceOrderResult.Placed(0), new PlaceOrderResult.AlreadyPlaced());
        var receiveOrder = A.CallTo(() => _clients.SendCoreAsync("ReceiveOrder",
            A<object?[]>.That.Matches(args => ((Order)args[0]!).Version == 0), CancellationToken.None));

        await _subscriber.Handle(message);
        receiveOrder.MustHaveHappenedOnceExactly();

        await _subscriber.Handle(message);
        receiveOrder.MustHaveHappenedOnceExactly();
    }

    private static OrderPlacedMessage NewMessage() =>
        new(Guid.NewGuid(), [new OrderItem(Guid.NewGuid(), "Cappuccino", 1, 3.99m)], "John Doe");
}
