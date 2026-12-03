using FakeItEasy;
using Microsoft.Extensions.DependencyInjection;
using NCafe.Barista.Domain.Entities;
using NCafe.Barista.Domain.Events;
using NCafe.Barista.Domain.Messages;
using NCafe.Core.Domain;
using NCafe.Core.MessageBus;
using Shouldly;

namespace NCafe.Barista.Api.Tests;

// The handlers Program.cs subscribes for Cashier's messages, run as the consumer runs them: from the subscriber, in a
// scope of their own.
public class CashierSubscriptionsTests(BaristaWebApplicationFactory<Program> factory) : IClassFixture<BaristaWebApplicationFactory<Program>>
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    [Fact]
    public async Task OrderRemakeRequested_ReachesTheRemakeHandler()
    {
        var id = Guid.NewGuid();
        var completed = new BaristaOrder(id, [new Domain.ValueObjects.OrderItem(Guid.NewGuid(), "Latte", 1, 4m)], "Ana");
        completed.CompletePreparation();
        A.CallTo(() => factory.FakeRepository.GetLatest<BaristaOrder>(id)).Returns(completed);
        Event[]? saved = null;
        A.CallTo(() => factory.FakeRepository.Save(A<BaristaOrder>.That.Matches(o => o.Id == id)))
            .Invokes((AggregateRoot order) => saved = order.GetPendingEvents().ToArray())
            .Returns(2L);

        await Deliver(new OrderRemakeRequestedMessage(id, 1, DateTimeOffset.Parse("2026-12-03T10:10:00+00:00"))).WaitAsync(Timeout);

        saved.ShouldNotBeNull().Last().ShouldBeOfType<OrderRemakeRequested>().Remake.ShouldBe(1);
    }

    private async Task Deliver(IBusMessage message)
    {
        var subscriber = factory.Services.GetRequiredService<IMessageSubscriber>();
        await using var scope = factory.Services.CreateAsyncScope();
        await subscriber.Handlers[message.GetType()](scope.ServiceProvider, message);
    }
}
