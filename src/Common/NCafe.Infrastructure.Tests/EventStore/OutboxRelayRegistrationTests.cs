using KurrentDB.Client;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using NCafe.Core.Domain;
using NCafe.Core.MessageBus;
using NCafe.Infrastructure.EventStore;
using Shouldly;

namespace NCafe.Infrastructure.Tests.EventStore;

// Pure dependency injection: no broker and no event store.
public sealed class OutboxRelayRegistrationTests
{
    [Fact]
    public void DisabledRelay_RegistersNothing()
    {
        using var host = CreateHost(new() { ["EventStore:EnableOutboxRelay"] = "false" });

        host.Services.GetService<KurrentDBPersistentSubscriptionsClient>().ShouldBeNull();
        host.Services.GetServices<IHostedService>().OfType<EventStoreOutboxRelay>().ShouldBeEmpty();
    }

    [Theory]
    [InlineData("EventStore:OutboxRelay:Stream", "")]
    [InlineData("EventStore:OutboxRelay:GroupName", "")]
    [InlineData("EventStore:OutboxRelay:InitialRetryDelay", "00:00:00")]
    [InlineData("EventStore:OutboxRelay:InitialRetryDelay", "00:00:02", "EventStore:OutboxRelay:MaxRetryDelay", "00:00:01")]
    [InlineData("EventStore:OutboxRelay:MaxRetryDelay", "00:00:31")]
    [InlineData("EventStore:OutboxRelay:MaxRetryCount", "0")]
    [InlineData("EventStore:OutboxRelay:MaxRetryCount", "101")]
    public async Task InvalidRelaySettings_StopStartup(string key, string value, string? otherKey = null, string? otherValue = null)
    {
        var settings = new Dictionary<string, string?> { ["EventStore:EnableOutboxRelay"] = "true", [key] = value };
        if (otherKey is not null)
        {
            settings[otherKey] = otherValue;
        }

        using var host = CreateHost(settings);

        await Should.ThrowAsync<OptionsValidationException>(() => host.StartAsync());
    }

    private static IHost CreateHost(Dictionary<string, string?> settings)
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Configuration.Sources.Clear();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:eventstore"] = "esdb://localhost:2113?tls=false",
            ["ConnectionStrings:rabbitmq"] = "amqp://guest:guest@localhost:5672",
            ["EventStore:OutboxRelay:Stream"] = "$ce-order",
            ["EventStore:OutboxRelay:GroupName"] = "cashier-outbox-relay",
        });
        builder.Configuration.AddInMemoryCollection(settings);
        builder.AddEventStoreOutboxRelay<NoMapper>("eventstore");
        return builder.Build();
    }

    public sealed class NoMapper : IOutboxMessageMapper
    {
        public OutboxMapping Map(Event @event) => new OutboxMapping.Ignore();
    }
}
