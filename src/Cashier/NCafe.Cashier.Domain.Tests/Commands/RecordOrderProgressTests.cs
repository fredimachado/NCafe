using Microsoft.Extensions.Logging.Abstractions;
using NCafe.Cashier.Domain.Commands;
using NCafe.Cashier.Domain.Entities;
using NCafe.Cashier.Domain.Events;
using NCafe.Cashier.Domain.Exceptions;
using NCafe.Cashier.Domain.Payments;
using NCafe.Cashier.Domain.ValueObjects;
using NCafe.Core.Domain;
using NCafe.Core.Exceptions;
using NCafe.Core.Repositories;
using System.Collections.Generic;
using System.Threading;

namespace NCafe.Cashier.Domain.Tests.Commands;

public class RecordOrderProgressTests
{
    private readonly IRepository _repository = A.Fake<IRepository>();
    private readonly RecordOrderPreparingHandler _preparing;
    private readonly RecordOrderCompletedHandler _completed;

    // Each fixture's pending event count before the handler ran: a fixture's own events stay pending.
    private readonly Dictionary<Order, int> _pendingBefore = [];

    // What each Save received, captured during the call: FakeItEasy keeps the reference, not a snapshot.
    private readonly List<(Order Order, Event[] Appended)> _saved = [];

    public RecordOrderProgressTests()
    {
        _preparing = new RecordOrderPreparingHandler(_repository, NullLogger<RecordOrderPreparingHandler>.Instance);
        _completed = new RecordOrderCompletedHandler(_repository, NullLogger<RecordOrderCompletedHandler>.Instance);
        A.CallTo(() => _repository.Save(A<Order>._)).Invokes((AggregateRoot saved) => CaptureSave(saved)).Returns(4L);
    }

    [Fact]
    public async Task RecordOrderCompleted_SavesOnlyTheNewOrderCompletedEvent()
    {
        // Arrange
        var orderId = Guid.NewGuid();
        var completedAt = DateTimeOffset.UtcNow;
        Loads(orderId, PlacedOrder(orderId));

        // Act
        await _completed.Handle(new RecordOrderCompleted(orderId, completedAt, Remake: 0), CancellationToken.None);

        // Assert
        var (order, appended) = _saved.ShouldHaveSingleItem();
        var @event = appended.ShouldHaveSingleItem().ShouldBeOfType<OrderCompleted>();
        @event.Id.ShouldBe(orderId);
        @event.CompletedAt.ShouldBe(completedAt);
        order.Status.ShouldBe(OrderStatus.Completed);
    }

    [Fact]
    public async Task RecordOrderPreparing_SavesOnlyTheNewOrderPreparationStartedEvent()
    {
        // Arrange
        var orderId = Guid.NewGuid();
        var startedAt = DateTimeOffset.UtcNow;
        Loads(orderId, PlacedOrder(orderId));

        // Act
        await _preparing.Handle(new RecordOrderPreparing(orderId, startedAt, Remake: 0), CancellationToken.None);

        // Assert
        var (order, appended) = _saved.ShouldHaveSingleItem();
        var @event = appended.ShouldHaveSingleItem().ShouldBeOfType<OrderPreparationStarted>();
        @event.Id.ShouldBe(orderId);
        @event.StartedAt.ShouldBe(startedAt);
        order.Status.ShouldBe(OrderStatus.Preparing);
    }

    [Fact]
    public async Task RecordOrderCompleted_UnknownOrder_ThrowsOrderNotFound()
    {
        // Arrange
        var orderId = Guid.NewGuid();
        A.CallTo(() => _repository.GetLatest<Order>(orderId)).Returns((Order)null);

        // Act
        var exception = await Record.ExceptionAsync(
            () => _completed.Handle(new RecordOrderCompleted(orderId, DateTimeOffset.UtcNow, Remake: 0), CancellationToken.None));

        // Assert
        exception.ShouldBeOfType<OrderNotFoundException>().OrderId.ShouldBe(orderId);
        A.CallTo(() => _repository.Save(A<Order>._)).MustNotHaveHappened();
    }

    [Fact]
    public async Task RecordOrderCompleted_AlreadyCompleted_DoesNotSave()
    {
        // Arrange: the completion is still pending on the fixture, so "nothing new" must not mean "nothing pending".
        var orderId = Guid.NewGuid();
        Loads(orderId, PlacedOrder(orderId, o => o.Complete(DateTimeOffset.UtcNow, remake: 0)));

        // Act
        await _completed.Handle(new RecordOrderCompleted(orderId, DateTimeOffset.UtcNow, Remake: 0), CancellationToken.None);

        // Assert
        A.CallTo(() => _repository.Save(A<Order>._)).MustNotHaveHappened();
    }

    [Fact]
    public async Task RecordOrderPreparing_AfterCompleted_DoesNotSave()
    {
        // Arrange
        var orderId = Guid.NewGuid();
        Loads(orderId, PlacedOrder(orderId, o => o.Complete(DateTimeOffset.UtcNow, remake: 0)));

        // Act
        await _preparing.Handle(new RecordOrderPreparing(orderId, DateTimeOffset.UtcNow, Remake: 0), CancellationToken.None);

        // Assert
        A.CallTo(() => _repository.Save(A<Order>._)).MustNotHaveHappened();
    }

    [Fact]
    public async Task RecordOrderCompleted_AfterHandOver_DoesNotSave()
    {
        var id = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        Loads(id, HandedOverOrder(id, now));

        await _completed.Handle(new RecordOrderCompleted(id, now, Remake: 0), CancellationToken.None);

        A.CallTo(() => _repository.Save(A<Order>._)).MustNotHaveHappened();
    }

    [Fact]
    public async Task RecordOrderPreparing_AfterHandOver_DoesNotSave()
    {
        var id = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        Loads(id, HandedOverOrder(id, now));

        await _preparing.Handle(new RecordOrderPreparing(id, now, Remake: 0), CancellationToken.None);

        A.CallTo(() => _repository.Save(A<Order>._)).MustNotHaveHappened();
    }

    [Fact]
    public async Task RecordOrderCompleted_WhenTheSaveLosesToAStart_ReloadsAndEndsCompleted()
    {
        // Arrange
        var orderId = Guid.NewGuid();
        var first = PlacedOrder(orderId);
        var second = PlacedOrder(orderId, o => o.StartPreparation(DateTimeOffset.UtcNow, remake: 0));
        A.CallTo(() => _repository.GetLatest<Order>(orderId)).ReturnsNextFromSequence(first, second);
        var saves = 0;
        A.CallTo(() => _repository.Save(A<Order>._))
            .Invokes((AggregateRoot saved) => CaptureSave(saved))
            .ReturnsLazily(() => ++saves == 1
                ? Task.FromException<long>(new AggregateConflictException(typeof(Order), orderId))
                : Task.FromResult(5L));

        // Act
        await _completed.Handle(new RecordOrderCompleted(orderId, DateTimeOffset.UtcNow, Remake: 0), CancellationToken.None);

        // Assert
        A.CallTo(() => _repository.GetLatest<Order>(orderId)).MustHaveHappenedTwiceExactly();
        A.CallTo(() => _repository.Save(A<Order>._)).MustHaveHappenedTwiceExactly();
        var (order, appended) = _saved.Last();
        order.ShouldBeSameAs(second);
        appended.ShouldHaveSingleItem().ShouldBeOfType<OrderCompleted>();
        order.Status.ShouldBe(OrderStatus.Completed);
    }

    [Fact]
    public async Task RecordOrder_WhenEverySaveConflicts_RethrowsAfterThreeLoads()
    {
        // Arrange
        var orderId = Guid.NewGuid();
        A.CallTo(() => _repository.GetLatest<Order>(orderId)).ReturnsLazily(() => PlacedOrder(orderId));
        A.CallTo(() => _repository.Save(A<Order>._)).ThrowsAsync(new AggregateConflictException(typeof(Order), orderId));

        // Act
        var exception = await Record.ExceptionAsync(
            () => _completed.Handle(new RecordOrderCompleted(orderId, DateTimeOffset.UtcNow, Remake: 0), CancellationToken.None));

        // Assert
        exception.ShouldBeOfType<AggregateConflictException>();
        A.CallTo(() => _repository.GetLatest<Order>(orderId)).MustHaveHappened(3, Times.Exactly);
        A.CallTo(() => _repository.Save(A<Order>._)).MustHaveHappened(3, Times.Exactly);
    }

    [Fact]
    public async Task RecordOrderCompleted_ForAnUnrequestedRemake_ThrowsAndSavesNothing()
    {
        var orderId = Guid.NewGuid();
        Loads(orderId, PlacedOrder(orderId));

        await Should.ThrowAsync<ArgumentOutOfRangeException>(
            () => _completed.Handle(new RecordOrderCompleted(orderId, DateTimeOffset.UtcNow, Remake: 1), CancellationToken.None));

        A.CallTo(() => _repository.Save(A<Order>._)).MustNotHaveHappened();
    }

    [Fact]
    public async Task RecordOrderPreparing_DefaultOrderId_ThrowsArgumentException()
    {
        // Act
        var exception = await Record.ExceptionAsync(
            () => _preparing.Handle(new RecordOrderPreparing(Guid.Empty, DateTimeOffset.UtcNow, Remake: 0), CancellationToken.None));

        // Assert
        exception.ShouldBeAssignableTo<ArgumentException>();
        A.CallTo(() => _repository.GetLatest<Order>(A<Guid>._)).MustNotHaveHappened();
    }

    private void Loads(Guid orderId, Order order) =>
        A.CallTo(() => _repository.GetLatest<Order>(orderId)).Returns(order);

    private Order HandedOverOrder(Guid id, DateTimeOffset completedAt) =>
        PlacedOrder(id, order =>
        {
            order.Complete(completedAt, remake: 0);
            order.RecordPayment(order.RequestCharge(new PaymentToken("tok_approve"), completedAt).Charge, new PaymentResult.Approved("ref-1"), completedAt);
            order.HandOver(completedAt.AddMinutes(1));
        });

    private void CaptureSave(AggregateRoot saved)
    {
        var order = (Order)saved;
        _saved.Add((order, order.GetPendingEvents().Skip(_pendingBefore[order]).ToArray()));
    }

    // A fresh aggregate per call: its events stay pending (only Infrastructure clears them), so a test counts what the
    // handler appended after the fixture's own events.
    private Order PlacedOrder(Guid id, params Action<Order>[] then)
    {
        var order = new Order(id, "cashier-1", DateTimeOffset.UtcNow);
        order.AddItem(new OrderItem(Guid.NewGuid(), "Latte", 1, 4m));
        order.PlaceOrder(new Customer("John Doe"), DateTimeOffset.UtcNow);
        foreach (var step in then)
        {
            step(order);
        }

        _pendingBefore[order] = order.GetPendingEvents().Count;
        return order;
    }
}
