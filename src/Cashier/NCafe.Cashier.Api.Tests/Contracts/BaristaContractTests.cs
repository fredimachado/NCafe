using System.Text.Json;
using FakeItEasy;
using MediatR;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NCafe.Cashier.Api.Messaging;
using NCafe.Cashier.Domain.Commands;
using NCafe.Cashier.Domain.Entities;
using NCafe.Cashier.Domain.Events;
using NCafe.Cashier.Domain.Messages;
using NCafe.Cashier.Domain.ValueObjects;
using NCafe.Contracts;
using NCafe.Core.Domain;
using NCafe.Core.MessageBus;
using NCafe.Infrastructure.MessageBrokers.RabbitMQ;
using PactNet;
using PactNet.Verifier;
using Shouldly;
using Xunit.Abstractions;

namespace NCafe.Cashier.Api.Tests.Contracts;

// Both directions of the conversation with Barista: Cashier as provider of Barista-Cashier.json and as consumer of
// Cashier-Barista.json.
public sealed class BaristaContractTests(CashierWebApplicationFactory<Program> factory, ITestOutputHelper output)
    : IClassFixture<CashierWebApplicationFactory<Program>>
{
    // One test writes every interaction for the pair. The provider uses the same descriptions.
    internal const string OrderPreparationStarted = "an order preparation started message";
    internal const string OrderPrepared = "an order prepared message";

    private static readonly Guid OrderId = Guid.Parse("6f9619ff-8b86-d011-b42d-00c04fc964ff");

    [Fact]
    public async Task ExpectedMessages_AreHandled_AndMatchTheCommittedContract()
    {
        PactFiles.RequireUsageTrackingDisabled();
        var directory = new DirectoryInfo(Path.Combine(Path.GetTempPath(), "ncafe-pacts", Guid.NewGuid().ToString("N")));
        try
        {
            var config = new PactConfig { PactDir = directory.FullName, Outputters = [new XunitPactOutput(output)] };
            var pact = Pact.V4("Cashier", "Barista", config).WithMessageInteractions();
            var mediator = A.Fake<IMediator>();
            var subscriber = new BaristaMessagesSubscriber(mediator);
            var startedAt = DateTimeOffset.Parse("2026-12-03T09:55:00+00:00");
            var preparedAt = DateTimeOffset.Parse("2026-12-03T10:00:00+00:00");

            await MessageExpectations.Expect<OrderPreparationStartedMessage>(pact, OrderPreparationStarted,
                new OrderPreparationStartedMessage(OrderId, startedAt, 1), subscriber.Handle);
            await MessageExpectations.Expect<OrderPreparedMessage>(pact, OrderPrepared, new OrderPreparedMessage(OrderId, preparedAt, 1), subscriber.Handle);

            A.CallTo(() => mediator.Send(new RecordOrderPreparing(OrderId, startedAt, 1), A<CancellationToken>._))
                .MustHaveHappenedOnceExactly();
            A.CallTo(() => mediator.Send(new RecordOrderCompleted(OrderId, preparedAt, 1), A<CancellationToken>._))
                .MustHaveHappenedOnceExactly();

            var committed = PactFiles.Committed("Cashier", "Barista");
            PactFiles.MatchCommitted(new FileInfo(Path.Combine(directory.FullName, committed.Name)), committed);
        }
        finally
        {
            if (directory.Exists)
            {
                directory.Delete(recursive: true);
            }
        }
    }

    [Fact]
    public async Task PublishedMessages_SatisfyBaristasContract()
    {
        PactFiles.RequireUsageTrackingDisabled();
        var placed = PlacedOrderEvent();
        var canceled = CanceledOrderEvent();
        var remade = RemakeRequestedEvent();
        // The relay uses the stored event ID and aggregate ID.
        var placedIdentity = new MessageIdentity(Guid.NewGuid(), placed.Id);
        var canceledIdentity = new MessageIdentity(Guid.NewGuid(), canceled.Id);
        var remadeIdentity = new MessageIdentity(Guid.NewGuid(), remade.Id);
        var publishedPlaced = await PublishCapture.PublishAsync(Configuration, PublishedFor(placed), placedIdentity);
        var publishedCanceled = await PublishCapture.PublishAsync(Configuration, PublishedFor(canceled), canceledIdentity);
        var publishedRemade = await PublishCapture.PublishAsync(Configuration, PublishedFor(remade), remadeIdentity);

        publishedPlaced.MessageId.ShouldBe(placedIdentity.MessageId.ToString());
        publishedPlaced.CorrelationId.ShouldBe(placedIdentity.CorrelationId.ToString());
        publishedCanceled.MessageId.ShouldBe(canceledIdentity.MessageId.ToString());
        publishedCanceled.CorrelationId.ShouldBe(canceledIdentity.CorrelationId.ToString());
        publishedRemade.MessageId.ShouldBe(remadeIdentity.MessageId.ToString());
        publishedRemade.CorrelationId.ShouldBe(remadeIdentity.CorrelationId.ToString());

        PactFiles.VerifyExclusively(() =>
        {
            using var verifier = new PactVerifier("Cashier", new PactVerifierConfig { Outputters = [new XunitPactOutput(output)] });
            verifier
                // PactNet 5.0.1 needs an HTTP endpoint before message scenarios. See https://github.com/pact-foundation/pact-net/issues/530.
                .WithHttpEndpoint(new Uri("http://localhost"))
                .WithMessages(scenarios => scenarios
                    .Add("an order placed message", builder => Scenario(builder, publishedPlaced))
                    .Add("an order canceled message", builder => Scenario(builder, publishedCanceled))
                    .Add("an order remake requested message", builder => Scenario(builder, publishedRemade)))
                .WithFileSource(PactFiles.Committed("Barista", "Cashier"))
                .Verify();
        });
    }

    private IConfiguration Configuration => factory.Services.GetRequiredService<IConfiguration>();

    private static void Scenario(PactNet.Verifier.Messaging.IMessageScenarioBuilder builder, PublishCapture.Published published) => builder
        .WithMetadata(new Dictionary<string, string>
        {
            ["exchange"] = published.Exchange,
            ["routingKey"] = published.RoutingKey,
        })
        .WithContent(() => JsonSerializer.Deserialize<JsonElement>(published.Body));

    private static IBusMessage PublishedFor(Event @event)
        => new CashierOutboxMapper().Map(@event).ShouldBeOfType<OutboxMapping.Publish>().Message;

    private static Event PlacedOrderEvent()
    {
        var order = new Order(Guid.NewGuid(), "cashier-1", DateTimeOffset.UtcNow);
        order.AddItem(new Domain.ValueObjects.OrderItem(Guid.NewGuid(), "Mocha", 1, 4m));
        order.PlaceOrder(new Customer("John Doe"), DateTimeOffset.UtcNow);
        return order.GetPendingEvents().Last().ShouldBeOfType<OrderPlaced>();
    }

    private static Event CanceledOrderEvent()
    {
        var order = new Order(Guid.NewGuid(), "cashier-1", DateTimeOffset.UtcNow);
        order.AddItem(new Domain.ValueObjects.OrderItem(Guid.NewGuid(), "Mocha", 1, 4m));
        order.PlaceOrder(new Customer("John Doe"), DateTimeOffset.UtcNow);
        order.Cancel(DateTimeOffset.Parse("2026-12-03T10:05:00+00:00"));
        return order.GetPendingEvents().Last().ShouldBeOfType<OrderCanceled>();
    }

    private static Event RemakeRequestedEvent()
    {
        var order = new Order(Guid.NewGuid(), "cashier-1", DateTimeOffset.UtcNow);
        order.AddItem(new Domain.ValueObjects.OrderItem(Guid.NewGuid(), "Mocha", 1, 4m));
        order.PlaceOrder(new Customer("John Doe"), DateTimeOffset.UtcNow);
        order.Complete(DateTimeOffset.UtcNow, remake: 0);
        order.RequestRemake(DateTimeOffset.Parse("2026-12-03T10:10:00+00:00"));
        return order.GetPendingEvents().Last().ShouldBeOfType<OrderRemakeRequested>();
    }
}
