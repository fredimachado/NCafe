using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using NCafe.Cashier.Domain.Messages;
using NCafe.Cashier.Domain.ReadModels;
using NCafe.Cashier.Worker.Projections;
using NCafe.Core.MessageBus;
using NCafe.Core.Projections;
using NCafe.Infrastructure.EventStore;
using NCafe.Infrastructure.MessageBrokers.RabbitMQ;
using Shouldly;

namespace NCafe.Cashier.Worker.Tests;

public class WorkerHostTests(CashierWorkerFactory factory) : IClassFixture<CashierWorkerFactory>
{
    [Fact]
    public void WorkerHost_RunsTheOrderProjectionAndTheRelay()
    {
        var services = factory.Services;
        factory.RegisteredHostedServices.ShouldBe(
            [typeof(OrderProjectionService), typeof(EventStoreOutboxRelay)], ignoreOrder: true);
        services.GetRequiredService<IOutboxMessageMapper>().ShouldBeOfType<CashierOutboxMapper>();
        services.GetRequiredService<IServiceProviderIsService>().IsService(typeof(IProjectionService<Order>)).ShouldBeTrue();
    }

    [Fact]
    public void WorkerHost_RelaysTheOrderStreamToTheCashierExchange()
    {
        var relay = factory.Services.GetRequiredService<IOptions<OutboxRelaySettings>>().Value;
        (relay.Stream, relay.GroupName).ShouldBe(("$ce-order", "cashier-outbox-relay"));
        factory.Services.GetRequiredService<IOptions<RabbitMqSettings>>().Value.ExchangeName.ShouldBe("cashier");
    }
}
