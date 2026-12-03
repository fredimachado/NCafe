using System.Linq.Expressions;
using FakeItEasy;
using Microsoft.Extensions.DependencyInjection;
using NCafe.Cashier.Domain.Messages;
using NCafe.Cashier.Domain.ReadModels;
using NCafe.Core.MessageBus;
using Shouldly;

namespace NCafe.Cashier.Api.Tests;

// The handlers Program.cs subscribes, run as the consumer runs them: from the subscriber, in a scope of their own.
// The consumer acknowledges a message when its handler completes, so a handler must not complete before its write.
public class ProductSubscriptionsTests(CashierWebApplicationFactory<Program> factory) : IClassFixture<CashierWebApplicationFactory<Program>>
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    [Fact]
    public async Task ProductCreated_CompletesOnlyWhenTheCatalogWriteIsDurable()
    {
        var id = Guid.NewGuid();
        var write = HoldWrite(() => factory.FakeProductWriter.PutIfNewer(A<Product>.That.Matches(p => p.Id == id)), out var called);

        var handled = Deliver(new ProductCreatedMessage(id, "Latte", "Espresso and steamed milk", 3.5m, 0));
        await called.WaitAsync(Timeout);

        handled.IsCompleted.ShouldBeFalse();
        write.SetResult();
        await handled.WaitAsync(Timeout);
        A.CallTo(() => factory.FakeProductWriter.PutIfNewer(A<Product>.That.Matches(
                p => p.Id == id && p.Name == "Latte" && p.Description == "Espresso and steamed milk" && p.Price == 3.5m
                     && p.Version == 0 && !p.IsDeleted)))
            .MustHaveHappenedOnceExactly();
    }

    [Fact]
    public async Task ProductCreated_FailsWhenTheCatalogWriteFails()
    {
        var id = Guid.NewGuid();
        var write = HoldWrite(() => factory.FakeProductWriter.PutIfNewer(A<Product>.That.Matches(p => p.Id == id)), out _);
        write.SetException(new InvalidOperationException("Redis did not fsync."));

        var exception = await Should.ThrowAsync<InvalidOperationException>(
            () => Deliver(new ProductCreatedMessage(id, "Latte", "", 3.5m, 0)).WaitAsync(Timeout));

        exception.Message.ShouldBe("Redis did not fsync.");
    }

    [Fact]
    public async Task ProductChanged_CompletesOnlyWhenTheCatalogWriteIsDurable()
    {
        var id = Guid.NewGuid();
        var write = HoldWrite(() => factory.FakeProductWriter.PutIfNewer(A<Product>.That.Matches(p => p.Id == id)), out var called);

        var handled = Deliver(new ProductChangedMessage(id, "Flat white", "Velvet milk", 4.2m, 2));
        await called.WaitAsync(Timeout);

        handled.IsCompleted.ShouldBeFalse();
        write.SetResult();
        await handled.WaitAsync(Timeout);
        A.CallTo(() => factory.FakeProductWriter.PutIfNewer(A<Product>.That.Matches(
                p => p.Id == id && p.Name == "Flat white" && p.Description == "Velvet milk" && p.Price == 4.2m
                     && p.Version == 2 && !p.IsDeleted)))
            .MustHaveHappenedOnceExactly();
    }

    [Fact]
    public async Task ProductChanged_FailsWhenTheCatalogWriteFails()
    {
        var id = Guid.NewGuid();
        var write = HoldWrite(() => factory.FakeProductWriter.PutIfNewer(A<Product>.That.Matches(p => p.Id == id)), out _);
        write.SetException(new InvalidOperationException("Redis did not fsync."));

        var exception = await Should.ThrowAsync<InvalidOperationException>(
            () => Deliver(new ProductChangedMessage(id, "Flat white", "", 4.2m, 2)).WaitAsync(Timeout));

        exception.Message.ShouldBe("Redis did not fsync.");
    }

    [Fact]
    public async Task ProductDeleted_CompletesOnlyWhenTheTombstoneIsDurable()
    {
        var id = Guid.NewGuid();
        var write = HoldWrite(() => factory.FakeProductWriter.PutIfNewer(A<Product>.That.Matches(p => p.Id == id)), out var called);

        var handled = Deliver(new ProductDeletedMessage(id, 3));
        await called.WaitAsync(Timeout);

        handled.IsCompleted.ShouldBeFalse();
        write.SetResult();
        await handled.WaitAsync(Timeout);
        A.CallTo(() => factory.FakeProductWriter.PutIfNewer(A<Product>.That.Matches(p => p.Id == id && p.IsDeleted && p.Version == 3)))
            .MustHaveHappenedOnceExactly();
    }

    [Fact]
    public async Task ProductDeleted_FailsWhenTheTombstoneWriteFails()
    {
        var id = Guid.NewGuid();
        var write = HoldWrite(() => factory.FakeProductWriter.PutIfNewer(A<Product>.That.Matches(p => p.Id == id)), out _);
        write.SetException(new InvalidOperationException("Redis did not fsync."));

        var exception = await Should.ThrowAsync<InvalidOperationException>(
            () => Deliver(new ProductDeletedMessage(id, 3)).WaitAsync(Timeout));

        exception.Message.ShouldBe("Redis did not fsync.");
    }

    // The writer call returns the returned source's task, which the test completes; `called` completes when it is made.
    private static TaskCompletionSource HoldWrite(Expression<Func<Task>> writerCall, out Task called)
    {
        var write = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        A.CallTo(writerCall).ReturnsLazily(() =>
        {
            started.TrySetResult();
            return write.Task;
        });
        called = started.Task;
        return write;
    }

    private async Task Deliver(IBusMessage message)
    {
        var subscriber = factory.Services.GetRequiredService<IMessageSubscriber>();
        await using var scope = factory.Services.CreateAsyncScope();
        await subscriber.Handlers[message.GetType()](scope.ServiceProvider, message);
    }
}
