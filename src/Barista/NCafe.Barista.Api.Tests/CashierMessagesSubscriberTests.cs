using FakeItEasy;
using MediatR;
using Microsoft.AspNetCore.SignalR;
using NCafe.Barista.Api.Hubs;
using NCafe.Barista.Api.Messaging;
using NCafe.Barista.Domain.Commands;
using NCafe.Barista.Domain.Messages;
using NCafe.Shared.Hubs;
using Shouldly;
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
                A<object?[]>.That.Matches(args => ((Order)args[0]!).Version == 7 && ((Order)args[0]!).Remake == 0), CancellationToken.None))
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

    [Fact]
    public async Task Reopened_AnnouncesTheTicketAtTheRemakeVersionToEveryClient()
    {
        var message = new OrderRemakeRequestedMessage(Guid.NewGuid(), 1, DateTimeOffset.Parse("2026-12-03T10:10:00+00:00"));
        var placedAt = DateTimeOffset.Parse("2026-12-03T09:00:00+00:00");
        A.CallTo(() => _mediator.Send(new RemakeOrder(message.Id, 1, message.RequestedAt), CancellationToken.None))
            .Returns<RemakeOrderResult>(new RemakeOrderResult.Reopened(9, 1, "Ana",
                [new NCafe.Barista.Domain.ValueObjects.OrderItem(Guid.NewGuid(), "Latte", 2, 3.5m)], placedAt));
        Order? announced = null;
        A.CallTo(() => _clients.SendCoreAsync("ReceiveOrder", A<object?[]>._, CancellationToken.None))
            .Invokes((string _, object?[] args, CancellationToken _) => announced = args.ShouldHaveSingleItem().ShouldBeOfType<Order>());

        await _subscriber.Handle(message);

        announced = announced.ShouldNotBeNull();
        announced.Id.ShouldBe(message.Id);
        announced.Version.ShouldBe(9);
        announced.Remake.ShouldBe(1);
        announced.Customer.ShouldBe("Ana");
        announced.OrderPlacedAt.ShouldBe(placedAt);
        announced.OrderItems.ShouldBe([new NCafe.Shared.Hubs.OrderItem("Latte", 2)]);
        A.CallTo(() => _clients.SendCoreAsync(A<string>._, A<object?[]>._, A<CancellationToken>._)).MustHaveHappenedOnceExactly();
    }

    [Fact]
    public async Task RemakeIgnored_AnnouncesNothing()
    {
        var message = new OrderRemakeRequestedMessage(Guid.NewGuid(), 1, DateTimeOffset.Parse("2026-12-03T10:10:00+00:00"));
        A.CallTo(() => _mediator.Send(new RemakeOrder(message.Id, 1, message.RequestedAt), CancellationToken.None))
            .Returns<RemakeOrderResult>(new RemakeOrderResult.Ignored());

        await _subscriber.Handle(message);

        A.CallTo(() => _mediator.Send(new RemakeOrder(message.Id, 1, message.RequestedAt), CancellationToken.None))
            .MustHaveHappenedOnceExactly();
        A.CallTo(() => _clients.SendCoreAsync(A<string>._, A<object?[]>._, A<CancellationToken>._)).MustNotHaveHappened();
    }

    private static OrderPlacedMessage NewMessage() =>
        new(Guid.NewGuid(), [new OrderItem(Guid.NewGuid(), "Cappuccino", 1, 3.99m)], "John Doe");
}
