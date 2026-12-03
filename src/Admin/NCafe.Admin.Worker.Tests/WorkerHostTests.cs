using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using NCafe.Admin.Domain.Messages;
using NCafe.Admin.Domain.ReadModels;
using NCafe.Admin.Worker.Projections;
using NCafe.Core.MessageBus;
using NCafe.Core.Projections;
using NCafe.Infrastructure.EventStore;
using NCafe.Infrastructure.MessageBrokers.RabbitMQ;
using Shouldly;

namespace NCafe.Admin.Worker.Tests;

public class WorkerHostTests(AdminWorkerFactory factory) : IClassFixture<AdminWorkerFactory>
{
    [Fact]
    public void WorkerHost_RunsTheProductProjectionAndTheRelay()
    {
        var services = factory.Services;
        factory.RegisteredHostedServices.ShouldBe(
            [typeof(ProductProjectionService), typeof(EventStoreOutboxRelay)], ignoreOrder: true);
        services.GetRequiredService<IOutboxMessageMapper>().ShouldBeOfType<AdminOutboxMapper>();
        services.GetRequiredService<IServiceProviderIsService>().IsService(typeof(IProjectionService<Product>)).ShouldBeTrue();
    }

    [Fact]
    public void WorkerHost_RelaysTheProductStreamToTheAdminExchange()
    {
        var relay = factory.Services.GetRequiredService<IOptions<OutboxRelaySettings>>().Value;
        (relay.Stream, relay.GroupName).ShouldBe(("$ce-product", "admin-outbox-relay"));
        factory.Services.GetRequiredService<IOptions<RabbitMqSettings>>().Value.ExchangeName.ShouldBe("admin");
    }
}
