using KurrentDB.Client;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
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
}
