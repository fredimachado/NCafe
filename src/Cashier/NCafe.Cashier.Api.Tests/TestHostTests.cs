using FakeItEasy;
using KurrentDB.Client;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using NCafe.Cashier.Domain.Events;
using NCafe.Cashier.Domain.ReadModels;
using NCafe.Core.Projections;
using NCafe.Infrastructure.EventStore;
using Shouldly;

namespace NCafe.Cashier.Api.Tests;

public class TestHostTests(CashierWebApplicationFactory<Program> factory) : IClassFixture<CashierWebApplicationFactory<Program>>
{
    [Fact]
    public void TestHost_RegistersNoOutboxRelay()
    {
        factory.Services.GetServices<IHostedService>().OfType<EventStoreOutboxRelay>().ShouldBeEmpty();
        factory.Services.GetService<KurrentDBPersistentSubscriptionsClient>().ShouldBeNull();
    }

    [Fact]
    public void TestHost_RunsTheOrderProjectionOnAFake()
    {
        factory.Services.GetRequiredService<IProjectionService<Order>>().ShouldBeSameAs(factory.FakeOrderProjection);
        A.CallTo(() => factory.FakeOrderProjection.OnCreate(A<Func<OrderPlaced, Order>>._)).MustHaveHappenedOnceExactly();
    }
}
