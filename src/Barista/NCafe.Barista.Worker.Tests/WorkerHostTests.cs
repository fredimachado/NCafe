using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using NCafe.Barista.Domain.Messages;
using NCafe.Barista.Domain.ReadModels;
using NCafe.Barista.Worker.Projections;
using NCafe.Core.MessageBus;
using NCafe.Core.Projections;
using NCafe.Infrastructure.EventStore;
using NCafe.Infrastructure.MessageBrokers.RabbitMQ;
using Shouldly;

namespace NCafe.Barista.Worker.Tests;

public class WorkerHostTests(BaristaWorkerFactory factory) : IClassFixture<BaristaWorkerFactory>
{
    [Fact]
    public void WorkerHost_RunsTheBaristaOrderProjectionAndTheRelay()
    {
        var services = factory.Services;
        factory.RegisteredHostedServices.ShouldBe(
            [typeof(BaristaOrderProjectionService), typeof(EventStoreOutboxRelay)], ignoreOrder: true);
        services.GetRequiredService<IOutboxMessageMapper>().ShouldBeOfType<BaristaOutboxMapper>();
        services.GetRequiredService<IServiceProviderIsService>().IsService(typeof(IProjectionService<BaristaOrder>)).ShouldBeTrue();
    }

    [Fact]
    public void WorkerHost_RelaysTheBaristaOrderStreamToTheBaristaExchange()
    {
        var relay = factory.Services.GetRequiredService<IOptions<OutboxRelaySettings>>().Value;
        (relay.Stream, relay.GroupName).ShouldBe(("$ce-baristaOrder", "barista-outbox-relay"));
        factory.Services.GetRequiredService<IOptions<RabbitMqSettings>>().Value.ExchangeName.ShouldBe("barista");
    }
}
