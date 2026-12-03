using KurrentDB.Client;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using NCafe.Cashier.Domain.ReadModels;
using NCafe.Contracts;
using NCafe.Core.Projections;
using NCafe.Core.ReadModels;
using NCafe.Infrastructure.EventStore;
using NCafe.Infrastructure.ReadModels;
using Shouldly;

namespace NCafe.Cashier.Api.Tests;

public class TestHostTests(CashierWebApplicationFactory<Program> factory) : IClassFixture<CashierWebApplicationFactory<Program>>
{
    [Fact]
    public void TestHost_RunsNoProjectionOrRelay()
    {
        var registrations = factory.Services.GetRequiredService<IServiceProviderIsService>();
        registrations.IsService(typeof(IProjectionService<Order>)).ShouldBeFalse();
        registrations.IsService(typeof(IReadModelWriter<Order>)).ShouldBeFalse();
        factory.Services.GetServices<IHostedService>().OfType<EventStoreOutboxRelay>().ShouldBeEmpty();
        registrations.IsService(typeof(KurrentDBPersistentSubscriptionsClient)).ShouldBeFalse();
    }

    [Fact]
    public void TestHost_ReadsTheKeyPrefixItsWorkerWrites()
    {
        var apiPrefix = factory.Services.GetRequiredService<IOptions<ReadModelSettings>>().Value.KeyPrefix;
        apiPrefix.ShouldBe(RepositoryFiles.WorkerSettings("Cashier")["ReadModels:KeyPrefix"]);
    }
}
