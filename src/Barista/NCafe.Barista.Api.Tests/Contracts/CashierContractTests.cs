using System.Text;
using System.Text.Json;
using FakeItEasy;
using MediatR;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NCafe.Barista.Api.Hubs;
using NCafe.Barista.Api.Messaging;
using NCafe.Barista.Domain.Commands;
using NCafe.Barista.Domain.Entities;
using NCafe.Barista.Domain.Events;
using NCafe.Barista.Domain.Messages;
using NCafe.Contracts;
using NCafe.Core.Domain;
using NCafe.Core.MessageBus;
using NCafe.Infrastructure.MessageBrokers.RabbitMQ;
using PactNet;
using PactNet.Verifier;
using Shouldly;
using Xunit.Abstractions;
using OrderItem = NCafe.Barista.Domain.Messages.OrderItem;

namespace NCafe.Barista.Api.Tests.Contracts;

// Both directions of the conversation with Cashier: Barista as consumer of Barista-Cashier.json and as provider of
// Cashier-Barista.json. The factory's host runs no relay (TestHost_RegistersNoOutboxRelay) and touches no KurrentDB;
// only its configuration is used, so the exchange name comes from Barista's appsettings.json.
public sealed class CashierContractTests(BaristaWebApplicationFactory<Program> factory, ITestOutputHelper output)
    : IClassFixture<BaristaWebApplicationFactory<Program>>
{
    // One test writes every interaction for the pair. The provider uses the same descriptions.
    internal const string OrderPlaced = "an order placed message";
    internal const string OrderCanceled = "an order canceled message";
    internal const string OrderRemakeRequested = "an order remake requested message";

    [Fact]
    public async Task ExpectedMessages_AreHandled_AndMatchTheCommittedContract()
    {
        PactFiles.RequireUsageTrackingDisabled();
        var directory = new DirectoryInfo(Path.Combine(Path.GetTempPath(), "ncafe-pacts", Guid.NewGuid().ToString("N")));
        try
        {
            var config = new PactConfig { PactDir = directory.FullName, Outputters = [new XunitPactOutput(output)] };
            var pact = Pact.V4("Barista", "Cashier", config).WithMessageInteractions();
            var example = new OrderPlacedMessage(Guid.Parse("6f9619ff-8b86-d011-b42d-00c04fc964ff"),
                [new OrderItem(Guid.Parse("3f2504e0-4f89-11d3-9a0c-0305e82c3301"), "Latte", 2, 3.5m)], "Ada");
            var exampleBody = JsonSerializer.Deserialize<JsonElement>(RabbitMqWireFormat.Serialize(example));
            var canceledExample = new OrderCanceledMessage(
                Guid.Parse("6f9619ff-8b86-d011-b42d-00c04fc964ff"),
                DateTimeOffset.Parse("2026-12-03T10:05:00+00:00"));
            var canceledBody = JsonSerializer.Deserialize<JsonElement>(RabbitMqWireFormat.Serialize(canceledExample));
            var remakeExample = new OrderRemakeRequestedMessage(
                Guid.Parse("6f9619ff-8b86-d011-b42d-00c04fc964ff"),
                1,
                DateTimeOffset.Parse("2026-12-03T10:10:00+00:00"));
            var remakeBody = JsonSerializer.Deserialize<JsonElement>(RabbitMqWireFormat.Serialize(remakeExample));
            var mediator = A.Fake<IMediator>();
            A.CallTo(() => mediator.Send(A<PlaceOrder>._, CancellationToken.None)).Returns(new PlaceOrderResult.Placed(0));
            A.CallTo(() => mediator.Send(A<CancelOrder>._, CancellationToken.None)).Returns(CancelOrderResult.Canceled);
            A.CallTo(() => mediator.Send(A<RemakeOrder>._, CancellationToken.None)).Returns<RemakeOrderResult>(new RemakeOrderResult.Ignored());
            var hub = A.Fake<IHubContext<OrderHub>>();
            A.CallTo(() => hub.Clients.All).Returns(A.Fake<IClientProxy>());
            var subscriber = new CashierMessagesSubscriber(mediator, hub);

            await pact.ExpectsToReceive(OrderPlaced)
                .WithMetadata("exchange", RabbitMqWireFormat.SubscribeExchange(typeof(OrderPlacedMessage), configuredExchange: null))
                .WithMetadata("routingKey", RabbitMqWireFormat.RoutingKey(typeof(OrderPlacedMessage)))
                .WithJsonContent(PactFiles.BodyExpectation(exampleBody))
                .VerifyAsync<JsonElement>(async body =>
                {
                    var message = (OrderPlacedMessage)RabbitMqWireFormat.Deserialize(
                        Encoding.UTF8.GetBytes(body.GetRawText()), typeof(OrderPlacedMessage));
                    await subscriber.Handle(message);
                });

            await pact.ExpectsToReceive(OrderCanceled)
                .WithMetadata("exchange", RabbitMqWireFormat.SubscribeExchange(typeof(OrderCanceledMessage), configuredExchange: null))
                .WithMetadata("routingKey", RabbitMqWireFormat.RoutingKey(typeof(OrderCanceledMessage)))
                .WithJsonContent(PactFiles.BodyExpectation(canceledBody))
                .VerifyAsync<JsonElement>(async body =>
                {
                    var message = (OrderCanceledMessage)RabbitMqWireFormat.Deserialize(
                        Encoding.UTF8.GetBytes(body.GetRawText()), typeof(OrderCanceledMessage));
                    await subscriber.Handle(message);
                });

            await pact.ExpectsToReceive(OrderRemakeRequested)
                .WithMetadata("exchange", RabbitMqWireFormat.SubscribeExchange(typeof(OrderRemakeRequestedMessage), configuredExchange: null))
                .WithMetadata("routingKey", RabbitMqWireFormat.RoutingKey(typeof(OrderRemakeRequestedMessage)))
                .WithJsonContent(PactFiles.BodyExpectation(remakeBody))
                .VerifyAsync<JsonElement>(async body =>
                {
                    var message = (OrderRemakeRequestedMessage)RabbitMqWireFormat.Deserialize(
                        Encoding.UTF8.GetBytes(body.GetRawText()), typeof(OrderRemakeRequestedMessage));
                    await subscriber.Handle(message);
                });

            var expectedItem = new Domain.Commands.OrderItem(example.OrderItems[0].ProductId, "Latte", 2, 3.5m);
            A.CallTo(() => mediator.Send(A<PlaceOrder>.That.Matches(command =>
                    command.Id == example.Id && command.Customer == "Ada" &&
                    command.OrderItems.SequenceEqual(new[] { expectedItem })), CancellationToken.None))
                .MustHaveHappenedOnceExactly();
            A.CallTo(() => mediator.Send(new CancelOrder(canceledExample.Id, canceledExample.CanceledAt), CancellationToken.None))
                .MustHaveHappenedOnceExactly();
            A.CallTo(() => mediator.Send(new RemakeOrder(remakeExample.Id, 1, remakeExample.RequestedAt), CancellationToken.None))
                .MustHaveHappenedOnceExactly();

            var committed = PactFiles.Committed("Barista", "Cashier");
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
    public async Task PublishedMessages_SatisfyCashiersContract()
    {
        PactFiles.RequireUsageTrackingDisabled();
        var order = new BaristaOrder(Guid.NewGuid(), [new Domain.ValueObjects.OrderItem(Guid.NewGuid(), "Latte", 1, 4m)], "Ada");
        order.StartPreparation();
        var started = order.GetPendingEvents().Last().ShouldBeOfType<OrderPreparationStarted>();
        order.CompletePreparation();
        var prepared = order.GetPendingEvents().Last().ShouldBeOfType<OrderPrepared>();
        // The relay uses the stored event ID and aggregate ID.
        var startedIdentity = new MessageIdentity(Guid.NewGuid(), order.Id);
        var preparedIdentity = new MessageIdentity(Guid.NewGuid(), order.Id);
        var publishedStarted = await PublishCapture.PublishAsync(Configuration, PublishedFor(started), startedIdentity);
        var publishedPrepared = await PublishCapture.PublishAsync(Configuration, PublishedFor(prepared), preparedIdentity);

        publishedStarted.MessageId.ShouldBe(startedIdentity.MessageId.ToString());
        publishedStarted.CorrelationId.ShouldBe(startedIdentity.CorrelationId.ToString());
        publishedPrepared.MessageId.ShouldBe(preparedIdentity.MessageId.ToString());
        publishedPrepared.CorrelationId.ShouldBe(preparedIdentity.CorrelationId.ToString());

        PactFiles.VerifyExclusively(() =>
        {
            using var verifier = new PactVerifier("Barista", new PactVerifierConfig { Outputters = [new XunitPactOutput(output)] });
            verifier
                // PactNet 5.0.1 needs an HTTP endpoint before message scenarios. See https://github.com/pact-foundation/pact-net/issues/530.
                .WithHttpEndpoint(new Uri("http://localhost"))
                .WithMessages(scenarios => scenarios
                    .Add("an order preparation started message", builder => Scenario(builder, publishedStarted))
                    .Add("an order prepared message", builder => Scenario(builder, publishedPrepared)))
                .WithFileSource(PactFiles.Committed("Cashier", "Barista"))
                .Verify();
        });
    }

    private static void Scenario(PactNet.Verifier.Messaging.IMessageScenarioBuilder builder, PublishCapture.Published published) => builder
        .WithMetadata(new Dictionary<string, string>
        {
            ["exchange"] = published.Exchange,
            ["routingKey"] = published.RoutingKey,
        })
        .WithContent(() => JsonSerializer.Deserialize<JsonElement>(published.Body));

    private IConfiguration Configuration => factory.Services.GetRequiredService<IConfiguration>();

    private static IBusMessage PublishedFor(Event @event)
        => new BaristaOutboxMapper().Map(@event).ShouldBeOfType<OutboxMapping.Publish>().Message;
}
