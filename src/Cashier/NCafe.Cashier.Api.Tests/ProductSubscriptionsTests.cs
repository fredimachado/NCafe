using FakeItEasy;
using Microsoft.Extensions.DependencyInjection;
using NCafe.Cashier.Domain.Messages;
using NCafe.Cashier.Domain.ReadModels;
using NCafe.Core.MessageBus;

namespace NCafe.Cashier.Api.Tests;

// The handlers Program.cs subscribes, run as the consumer runs them: from the subscriber, in a scope of their own.
public class ProductSubscriptionsTests(CashierWebApplicationFactory<Program> factory) : IClassFixture<CashierWebApplicationFactory<Program>>
{
    [Fact]
    public async Task ProductCreated_AddsTheProductToTheCatalog()
    {
        var id = Guid.NewGuid();

        await Deliver(new ProductCreatedMessage(id, "Latte", 3.5m));

        A.CallTo(() => factory.FakeProductWriter.AddIfAbsent(A<Product>.That.Matches(
                p => p.Id == id && p.Name == "Latte" && p.Price == 3.5m && !p.IsDeleted)))
            .MustHaveHappenedOnceExactly();
    }

    [Fact]
    public async Task ProductDeleted_PutsATombstone()
    {
        var id = Guid.NewGuid();

        await Deliver(new ProductDeletedMessage(id));

        A.CallTo(() => factory.FakeProductWriter.Put(A<Product>.That.Matches(p => p.Id == id && p.IsDeleted)))
            .MustHaveHappenedOnceExactly();
    }

    private async Task Deliver(IBusMessage message)
    {
        var subscriber = factory.Services.GetRequiredService<IMessageSubscriber>();
        await using var scope = factory.Services.CreateAsyncScope();
        await subscriber.Handlers[message.GetType()](scope.ServiceProvider, message);
    }
}
