using System.Text.Json;
using FakeItEasy;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NCafe.Cashier.Domain.Entities;
using NCafe.Cashier.Domain.Events;
using NCafe.Cashier.Domain.Messages;
using NCafe.Cashier.Domain.ValueObjects;
using NCafe.Contracts;
using NCafe.Core.Domain;
using NCafe.Core.MessageBus;
using NCafe.Infrastructure.MessageBrokers.RabbitMQ;
using PactNet.Verifier;
using RabbitMQ.Client;
using Shouldly;
using Xunit.Abstractions;

namespace NCafe.Cashier.Api.Tests.Contracts;

public sealed class BaristaContractTests(CashierWebApplicationFactory<Program> factory, ITestOutputHelper output)
    : IClassFixture<CashierWebApplicationFactory<Program>>
{
    [Fact]
    public async Task PublishedMessages_SatisfyBaristasContract()
    {
        PactFiles.RequireUsageTrackingDisabled();
        var placed = PlacedOrderEvent();
        // The relay uses the stored event ID and aggregate ID.
        var identity = new MessageIdentity(Guid.NewGuid(), placed.Id);
        var published = await PublishAsync(PublishedFor(placed), identity);

        published.MessageId.ShouldBe(identity.MessageId.ToString());
        published.CorrelationId.ShouldBe(identity.CorrelationId.ToString());

        using var verifier = new PactVerifier("Cashier", new PactVerifierConfig { Outputters = [new XunitPactOutput(output)] });
        verifier
            // PactNet 5.0.1 needs an HTTP endpoint before message scenarios. See https://github.com/pact-foundation/pact-net/issues/530.
            .WithHttpEndpoint(new Uri("http://localhost"))
            .WithMessages(scenarios => scenarios.Add("an order placed message", builder => builder
                .WithMetadata(new Dictionary<string, string>
                {
                    ["exchange"] = published.Exchange,
                    ["routingKey"] = published.RoutingKey,
                })
                .WithContent(() => JsonSerializer.Deserialize<JsonElement>(published.Body))))
            .WithFileSource(PactFiles.Committed("Barista", "Cashier"))
            .Verify();
    }

    private sealed record Published(string Exchange, string RoutingKey, string? MessageId, string? CorrelationId, byte[] Body);

    private async Task<Published> PublishAsync(IBusMessage message, MessageIdentity identity)
    {
        var settings = factory.Services.GetRequiredService<IConfiguration>()
            .GetSection(RabbitMqSettings.SectionName).Get<RabbitMqSettings>() ?? new RabbitMqSettings();
        var connection = A.Fake<IConnection>();
        var channel = A.Fake<IChannel>();
        A.CallTo(() => connection.CreateChannelAsync(A<CreateChannelOptions?>._, A<CancellationToken>._))
            .Returns(Task.FromResult(channel));
        Published? published = null;
        A.CallTo(() => channel.BasicPublishAsync(A<string>._, A<string>._, A<bool>._, A<BasicProperties>._,
                A<ReadOnlyMemory<byte>>._, A<CancellationToken>._))
            .Invokes((string exchange, string routingKey, bool _, BasicProperties properties, ReadOnlyMemory<byte> body, CancellationToken _) =>
                published = new Published(exchange, routingKey, properties.MessageId, properties.CorrelationId, body.ToArray()));
        var publisher = new RabbitMqPublisher(connection, Options.Create(settings), NullLogger<RabbitMqPublisher>.Instance);

        await publisher.Publish(message, identity, TimeSpan.FromSeconds(30), CancellationToken.None);
        return published.ShouldNotBeNull();
    }

    private static IBusMessage PublishedFor(Event placed)
        => new CashierOutboxMapper().Map(placed).ShouldBeOfType<OutboxMapping.Publish>().Message;

    private static Event PlacedOrderEvent()
    {
        var order = new Order(Guid.NewGuid(), "cashier-1", DateTimeOffset.UtcNow);
        order.AddItem(new Domain.ValueObjects.OrderItem(Guid.NewGuid(), "Mocha", 1, 4m));
        order.PlaceOrder(new Customer("John Doe"), DateTimeOffset.UtcNow);
        return order.GetPendingEvents().Last().ShouldBeOfType<OrderPlaced>();
    }
}
