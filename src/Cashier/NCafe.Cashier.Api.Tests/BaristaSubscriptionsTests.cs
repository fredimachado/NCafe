using FakeItEasy;
using Microsoft.Extensions.DependencyInjection;
using NCafe.Cashier.Domain.Entities;
using NCafe.Cashier.Domain.Exceptions;
using NCafe.Cashier.Domain.Messages;
using NCafe.Cashier.Domain.ValueObjects;
using NCafe.Core.MessageBus;
using Shouldly;

namespace NCafe.Cashier.Api.Tests;

// The handlers Program.cs subscribes for Barista's progress messages, run as the consumer runs them: from the
// subscriber, in a scope of their own. The consumer acknowledges a message when its handler completes, so a handler
// must not complete before the order is saved.
public class BaristaSubscriptionsTests(CashierWebApplicationFactory<Program> factory) : IClassFixture<CashierWebApplicationFactory<Program>>
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    [Fact]
    public async Task OrderPrepared_CompletesOnlyWhenTheOrderIsSaved()
    {
        var id = Guid.NewGuid();
        A.CallTo(() => factory.FakeRepository.GetLatest<Order>(id)).ReturnsLazily(() => PlacedOrder(id));
        var save = HoldSave(id, out var called);

        var handled = Deliver(new OrderPreparedMessage(id, DateTimeOffset.UtcNow, Remake: 0));
        await called.WaitAsync(Timeout);

        handled.IsCompleted.ShouldBeFalse();
        save.SetResult(4);
        await handled.WaitAsync(Timeout);
        A.CallTo(() => factory.FakeRepository.Save(A<Order>.That.Matches(o => o.Id == id && o.Status == OrderStatus.Completed)))
            .MustHaveHappenedOnceExactly();
    }

    [Fact]
    public async Task OrderPrepared_FailsWhenTheSaveFails()
    {
        var id = Guid.NewGuid();
        A.CallTo(() => factory.FakeRepository.GetLatest<Order>(id)).ReturnsLazily(() => PlacedOrder(id));
        var save = HoldSave(id, out _);
        save.SetException(new InvalidOperationException("KurrentDB is unreachable."));

        var exception = await Should.ThrowAsync<InvalidOperationException>(
            () => Deliver(new OrderPreparedMessage(id, DateTimeOffset.UtcNow, Remake: 0)).WaitAsync(Timeout));

        exception.Message.ShouldBe("KurrentDB is unreachable.");
    }

    [Fact]
    public async Task OrderPrepared_ForUnknownOrder_ThrowsOrderNotFound()
    {
        var id = Guid.NewGuid();
        A.CallTo(() => factory.FakeRepository.GetLatest<Order>(id)).Returns(Task.FromResult<Order>(null!));

        var exception = await Should.ThrowAsync<OrderNotFoundException>(
            () => Deliver(new OrderPreparedMessage(id, DateTimeOffset.UtcNow, Remake: 0)).WaitAsync(Timeout));

        exception.OrderId.ShouldBe(id);
    }

    [Fact]
    public async Task OrderPrepared_Twice_SavesOnce()
    {
        var id = Guid.NewGuid();
        var preparedAt = DateTimeOffset.UtcNow;
        A.CallTo(() => factory.FakeRepository.GetLatest<Order>(id))
            .ReturnsNextFromSequence(PlacedOrder(id), PlacedOrder(id, o => o.Complete(preparedAt, remake: 0)));
        A.CallTo(() => factory.FakeRepository.Save(A<Order>.That.Matches(o => o.Id == id))).Returns(4L);

        await Deliver(new OrderPreparedMessage(id, preparedAt, Remake: 0)).WaitAsync(Timeout);
        await Deliver(new OrderPreparedMessage(id, preparedAt, Remake: 0)).WaitAsync(Timeout);

        A.CallTo(() => factory.FakeRepository.Save(A<Order>.That.Matches(o => o.Id == id))).MustHaveHappenedOnceExactly();
    }

    [Fact]
    public async Task OrderPreparationStarted_CompletesOnlyWhenTheOrderIsSaved()
    {
        var id = Guid.NewGuid();
        A.CallTo(() => factory.FakeRepository.GetLatest<Order>(id)).ReturnsLazily(() => PlacedOrder(id));
        var save = HoldSave(id, out var called);

        var handled = Deliver(new OrderPreparationStartedMessage(id, DateTimeOffset.UtcNow, Remake: 0));
        await called.WaitAsync(Timeout);

        handled.IsCompleted.ShouldBeFalse();
        save.SetResult(4);
        await handled.WaitAsync(Timeout);
        A.CallTo(() => factory.FakeRepository.Save(A<Order>.That.Matches(o => o.Id == id && o.Status == OrderStatus.Preparing)))
            .MustHaveHappenedOnceExactly();
    }

    [Fact]
    public async Task OrderPreparationStarted_AfterCompleted_DoesNotSave()
    {
        var id = Guid.NewGuid();
        A.CallTo(() => factory.FakeRepository.GetLatest<Order>(id))
            .ReturnsLazily(() => PlacedOrder(id, o => o.Complete(DateTimeOffset.UtcNow, remake: 0)));

        await Deliver(new OrderPreparationStartedMessage(id, DateTimeOffset.UtcNow, Remake: 0)).WaitAsync(Timeout);

        A.CallTo(() => factory.FakeRepository.Save(A<Order>.That.Matches(o => o.Id == id))).MustNotHaveHappened();
    }

    [Fact]
    public async Task OrderPrepared_FromAnEarlierPreparation_IsAcknowledgedWithoutSaving()
    {
        var id = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        A.CallTo(() => factory.FakeRepository.GetLatest<Order>(id))
            .ReturnsLazily(() => PlacedOrder(id, o => o.Complete(now, remake: 0), o => o.RequestRemake(now)));

        await Deliver(new OrderPreparedMessage(id, now, Remake: 0)).WaitAsync(Timeout);

        A.CallTo(() => factory.FakeRepository.Save(A<Order>.That.Matches(o => o.Id == id))).MustNotHaveHappened();
    }

    [Fact]
    public async Task OrderPrepared_ForAnUnrequestedRemake_Throws()
    {
        var id = Guid.NewGuid();
        A.CallTo(() => factory.FakeRepository.GetLatest<Order>(id)).ReturnsLazily(() => PlacedOrder(id));

        // An ArgumentException is permanent, so the consumer dead-letters the message (MessageFailureClassifier).
        await Should.ThrowAsync<ArgumentOutOfRangeException>(
            () => Deliver(new OrderPreparedMessage(id, DateTimeOffset.UtcNow, Remake: 1)).WaitAsync(Timeout));

        A.CallTo(() => factory.FakeRepository.Save(A<Order>.That.Matches(o => o.Id == id))).MustNotHaveHappened();
    }

    // Save for this order returns the returned source's task, which the test completes; `called` completes when it is made.
    private TaskCompletionSource<long> HoldSave(Guid id, out Task called)
    {
        var save = new TaskCompletionSource<long>(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        A.CallTo(() => factory.FakeRepository.Save(A<Order>.That.Matches(o => o.Id == id))).ReturnsLazily(() =>
        {
            started.TrySetResult();
            return save.Task;
        });
        called = started.Task;
        return save;
    }

    private static Order PlacedOrder(Guid id, params Action<Order>[] then)
    {
        var order = new Order(id, "cashier-1", DateTimeOffset.UtcNow);
        order.AddItem(new Domain.ValueObjects.OrderItem(Guid.NewGuid(), "Latte", 1, 4m));
        order.PlaceOrder(new Customer("John Doe"), DateTimeOffset.UtcNow);
        foreach (var step in then)
        {
            step(order);
        }

        return order;
    }

    private async Task Deliver(IBusMessage message)
    {
        var subscriber = factory.Services.GetRequiredService<IMessageSubscriber>();
        await using var scope = factory.Services.CreateAsyncScope();
        await subscriber.Handlers[message.GetType()](scope.ServiceProvider, message);
    }
}
