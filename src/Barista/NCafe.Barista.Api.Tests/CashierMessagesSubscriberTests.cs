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
    private readonly IOrderHubClient _clients = A.Fake<IOrderHubClient>();
    private readonly CashierMessagesSubscriber _subscriber;

    public CashierMessagesSubscriberTests()
    {
        var hubContext = A.Fake<IHubContext<OrderHub, IOrderHubClient>>();
        A.CallTo(() => hubContext.Clients.All).Returns(_clients);
        _subscriber = new CashierMessagesSubscriber(_mediator, hubContext);
    }

    [Fact]
    public async Task NotifiesWithThePlacedVersion()
    {
        A.CallTo(() => _mediator.Send(A<PlaceOrder>._, CancellationToken.None))
            .Returns<PlaceOrderResult>(new PlaceOrderResult.Placed(7));

        await _subscriber.Handle(NewMessage());

        A.CallTo(() => _clients.ReceiveOrder(A<Order>.That.Matches(order => order.Version == 7 && order.Remake == 0)))
            .MustHaveHappenedOnceExactly();
    }

    [Fact]
    public async Task DuplicateDelivery_NotifiesOnce()
    {
        var message = NewMessage();
        A.CallTo(() => _mediator.Send(A<PlaceOrder>._, CancellationToken.None))
            .ReturnsNextFromSequence<PlaceOrderResult>(new PlaceOrderResult.Placed(0), new PlaceOrderResult.AlreadyPlaced());
        var receiveOrder = A.CallTo(() => _clients.ReceiveOrder(A<Order>.That.Matches(order => order.Version == 0)));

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
        A.CallTo(() => _clients.OrderCanceled(new CanceledOrder(message.Id)))
            .MustHaveHappenedOnceExactly();
    }

    [Fact]
    public async Task AlreadyCanceled_AnnouncesAgain()
    {
        var message = new OrderCanceledMessage(Guid.NewGuid(), DateTimeOffset.UnixEpoch);
        A.CallTo(() => _mediator.Send(new CancelOrder(message.Id, message.CanceledAt), CancellationToken.None))
            .ReturnsNextFromSequence(CancelOrderResult.Canceled, CancelOrderResult.AlreadyCanceled);
        var announce = A.CallTo(() => _clients.OrderCanceled(new CanceledOrder(message.Id)));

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
        Fake.GetCalls(_clients).ShouldBeEmpty();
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
        A.CallTo(() => _clients.ReceiveOrder(A<Order>._))
            .Invokes((Order order) => announced = order);

        await _subscriber.Handle(message);

        announced = announced.ShouldNotBeNull();
        announced.Id.ShouldBe(message.Id);
        announced.Version.ShouldBe(9);
        announced.Remake.ShouldBe(1);
        announced.Customer.ShouldBe("Ana");
        announced.OrderPlacedAt.ShouldBe(placedAt);
        announced.OrderItems.ShouldBe([new NCafe.Shared.Hubs.OrderItem("Latte", 2)]);
        Fake.GetCalls(_clients).ShouldHaveSingleItem();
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
        Fake.GetCalls(_clients).ShouldBeEmpty();
    }

    private static OrderPlacedMessage NewMessage() =>
        new(Guid.NewGuid(), [new OrderItem(Guid.NewGuid(), "Cappuccino", 1, 3.99m)], "John Doe");
}
