using FakeItEasy;
using MediatR;
using Microsoft.AspNetCore.SignalR;
using NCafe.Barista.Api.Hubs;
using NCafe.Barista.Api.Messaging;
using NCafe.Barista.Domain.Commands;
using NCafe.Barista.Domain.Messages;
using NCafe.Shared.Hubs;
using Order = NCafe.Shared.Hubs.Order;
using OrderItem = NCafe.Barista.Domain.Messages.OrderItem;

namespace NCafe.Barista.Api.Tests;

public sealed class CashierMessagesSubscriberTests
{
    private readonly IMediator _mediator = A.Fake<IMediator>();
    private readonly IClientProxy _clients = A.Fake<IClientProxy>();
    private readonly CashierMessagesSubscriber _subscriber;

    public CashierMessagesSubscriberTests()
    {
        var hubContext = A.Fake<IHubContext<OrderHub>>();
        A.CallTo(() => hubContext.Clients.All).Returns(_clients);
        _subscriber = new CashierMessagesSubscriber(_mediator, hubContext);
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

    [Fact]
    public async Task Canceled_AnnouncesTheCancelToEveryClient()
    {
        var message = new OrderCanceledMessage(Guid.NewGuid(), DateTimeOffset.UnixEpoch);
        var command = new CancelOrder(message.Id, message.CanceledAt);
        A.CallTo(() => _mediator.Send(command, CancellationToken.None)).Returns(CancelOrderResult.Canceled);

        await _subscriber.Handle(message);

        A.CallTo(() => _mediator.Send(command, CancellationToken.None)).MustHaveHappenedOnceExactly();
        A.CallTo(() => _clients.SendCoreAsync("OrderCanceled", new object?[] { new CanceledOrder(message.Id) }, CancellationToken.None))
            .MustHaveHappenedOnceExactly();
    }

    [Fact]
    public async Task AlreadyCanceled_AnnouncesAgain()
    {
        var message = new OrderCanceledMessage(Guid.NewGuid(), DateTimeOffset.UnixEpoch);
        A.CallTo(() => _mediator.Send(new CancelOrder(message.Id, message.CanceledAt), CancellationToken.None))
            .ReturnsNextFromSequence(CancelOrderResult.Canceled, CancelOrderResult.AlreadyCanceled);
        var announce = A.CallTo(() => _clients.SendCoreAsync("OrderCanceled", new object?[] { new CanceledOrder(message.Id) }, CancellationToken.None));

        await _subscriber.Handle(message);
        announce.MustHaveHappenedOnceExactly();

        await _subscriber.Handle(message);
        announce.MustHaveHappenedTwiceExactly();
    }

    [Fact]
    public async Task CanceledBeforePlaced_AnnouncesNothing()
    {
        var message = new OrderCanceledMessage(Guid.NewGuid(), DateTimeOffset.UnixEpoch);
        var command = new CancelOrder(message.Id, message.CanceledAt);
        A.CallTo(() => _mediator.Send(command, CancellationToken.None)).Returns(CancelOrderResult.CanceledBeforePlaced);

        await _subscriber.Handle(message);

        A.CallTo(() => _mediator.Send(command, CancellationToken.None)).MustHaveHappenedOnceExactly();
        A.CallTo(() => _clients.SendCoreAsync(A<string>._, A<object?[]>._, A<CancellationToken>._)).MustNotHaveHappened();
    }

    private static OrderPlacedMessage NewMessage() =>
        new(Guid.NewGuid(), [new OrderItem(Guid.NewGuid(), "Cappuccino", 1, 3.99m)], "John Doe");
}
