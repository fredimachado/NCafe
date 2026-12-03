using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NCafe.Cashier.Domain.Entities;
using NCafe.Cashier.Domain.Events;
using NCafe.Cashier.Domain.Messages;
using NCafe.Cashier.Domain.ValueObjects;
using NCafe.Contracts;
using NCafe.Core.Domain;
using NCafe.Core.MessageBus;
using NCafe.Infrastructure.MessageBrokers.RabbitMQ;
using PactNet.Verifier;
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
        var published = await PublishCapture.PublishAsync(Configuration, PublishedFor(placed), identity);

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

    private IConfiguration Configuration => factory.Services.GetRequiredService<IConfiguration>();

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
