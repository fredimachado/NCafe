using FakeItEasy;
using MediatR;
using Microsoft.AspNetCore.SignalR;
using NCafe.Barista.Api.Hubs;
using NCafe.Barista.Api.Messaging;
using NCafe.Barista.Domain.Commands;
using NCafe.Barista.Domain.Messages;
using NCafe.Barista.Domain.ValueObjects;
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
    public async Task Placed_AnnouncesTheTicketEveryTime()
    {
        var message = NewMessage();
        var placedAt = DateTimeOffset.UnixEpoch;
        var first = new Ticket(message.Id, 0, 0, "Ada",
            [new Domain.ValueObjects.OrderItem(Guid.NewGuid(), "Latte", 2, 3.5m)], placedAt, null);
        var started = first with { Version = 1, PreparationStartedAt = placedAt.AddMinutes(1) };
        A.CallTo(() => _mediator.Send(A<PlaceOrder>._, CancellationToken.None))
            .ReturnsNextFromSequence<PlaceOrderResult>(new PlaceOrderResult.Placed(first), new PlaceOrderResult.Placed(started));
        var send = A.CallTo(() => _clients.ReceiveOrder(A<Order>._));
        var failure = new TimeoutException();
        send.ReturnsNextFromSequence(Task.FromException(failure), Task.CompletedTask);

        (await Should.ThrowAsync<TimeoutException>(() => _subscriber.Handle(message))).ShouldBeSameAs(failure);
        await _subscriber.Handle(message);

        send.MustHaveHappenedTwiceExactly();
        var payloads = Fake.GetCalls(_clients).Select(call => call.Arguments.Get<Order>(0).ShouldNotBeNull()).ToArray();
        payloads.Select(payload => payload.Version).ShouldBe([0L, 1L]);
        payloads.Select(payload => payload.PreparationStartedAt).ShouldBe([null, started.PreparationStartedAt]);
        foreach (var payload in payloads)
        {
            payload.Id.ShouldBe(message.Id);
            payload.OrderPlacedAt.ShouldBe(placedAt);
            payload.Remake.ShouldBe(0);
            payload.Customer.ShouldBe("Ada");
            payload.OrderItems.ShouldBe([new NCafe.Shared.Hubs.OrderItem("Latte", 2)]);
        }
    }

    // JsonRequired refuses a body without OrderItems, but an explicit null still binds. It must fail as an
    // ArgumentException, which the consumer dead-letters at once, as BaristaOrder does an empty list; a
    // NullReferenceException would be retried as transient.
    [Fact]
    public async Task Placed_WithNullOrderItems_ThrowsArgumentException_AndSendsNothing()
    {
        var message = NewMessage() with { OrderItems = null };

        var exception = await Record.ExceptionAsync(() => _subscriber.Handle(message));

        exception.ShouldBeAssignableTo<ArgumentException>();
        A.CallTo(_mediator).MustNotHaveHappened();
    }

    [Fact]
    public async Task PlacementIgnored_AnnouncesNothing()
    {
        A.CallTo(() => _mediator.Send(A<PlaceOrder>._, CancellationToken.None))
            .Returns<PlaceOrderResult>(new PlaceOrderResult.Ignored());

        await _subscriber.Handle(NewMessage());

        Fake.GetCalls(_clients).ShouldBeEmpty();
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
            .Returns<RemakeOrderResult>(new RemakeOrderResult.Reopened(new Ticket(message.Id, 9, 1, "Ana",
                [new Domain.ValueObjects.OrderItem(Guid.NewGuid(), "Latte", 2, 3.5m)], placedAt, null)));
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
        announced.PreparationStartedAt.ShouldBeNull();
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
