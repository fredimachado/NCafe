using KurrentDB.Client;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using NCafe.Admin.Domain.ReadModels;
using NCafe.Contracts;
using NCafe.Core.Projections;
using NCafe.Core.ReadModels;
using NCafe.Infrastructure.EventStore;
using NCafe.Infrastructure.ReadModels;
using RabbitMQ.Client;
using Shouldly;

namespace NCafe.Admin.Api.Tests;

public class TestHostTests(AdminWebApplicationFactory<Program> factory) : IClassFixture<AdminWebApplicationFactory<Program>>
{
    [Fact]
    public void TestHost_RunsNoProjectionOrRelay()
    {
        var registrations = factory.Services.GetRequiredService<IServiceProviderIsService>();
        registrations.IsService(typeof(IProjectionService<Product>)).ShouldBeFalse();
        registrations.IsService(typeof(IReadModelWriter<Product>)).ShouldBeFalse();
        factory.Services.GetServices<IHostedService>().OfType<EventStoreOutboxRelay>().ShouldBeEmpty();
        registrations.IsService(typeof(KurrentDBPersistentSubscriptionsClient)).ShouldBeFalse();
    }

    [Fact]
    public void TestHost_ReadsTheKeyPrefixItsWorkerWrites()
    {
        var apiPrefix = factory.Services.GetRequiredService<IOptions<ReadModelSettings>>().Value.KeyPrefix;
        apiPrefix.ShouldBe(RepositoryFiles.WorkerSettings("Admin")["ReadModels:KeyPrefix"]);
    }

    [Fact]
    public void TestHost_HasNoBroker()
    {
        var registrations = factory.Services.GetRequiredService<IServiceProviderIsService>();
        registrations.IsService(typeof(IConnection)).ShouldBeFalse();
    }
}
