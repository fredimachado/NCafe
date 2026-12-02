using System.Text.Json;
using FakeItEasy;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NCafe.Admin.Domain.Entities;
using NCafe.Admin.Domain.Events;
using NCafe.Admin.Domain.Messages;
using NCafe.Contracts;
using NCafe.Core.Domain;
using NCafe.Core.MessageBus;
using NCafe.Infrastructure.MessageBrokers.RabbitMQ;
using PactNet.Verifier;
using RabbitMQ.Client;
using Shouldly;
using Xunit.Abstractions;

namespace NCafe.Admin.Api.Tests.Contracts;

// The factory's host runs no relay (TestHost_RegistersNoOutboxRelay) and touches no KurrentDB; only its configuration
// is used, so the exchange name comes from Admin's appsettings.json.
public sealed class CashierContractTests(AdminWebApplicationFactory<Program> factory, ITestOutputHelper output)
    : IClassFixture<AdminWebApplicationFactory<Program>>
{
    [Fact]
    public async Task PublishedMessages_SatisfyCashiersContract()
    {
        PactFiles.RequireUsageTrackingDisabled();
        var product = new Product(Guid.NewGuid(), "Mocha", 4m);
        var created = product.GetPendingEvents().Single().ShouldBeOfType<ProductCreated>();
        product.Delete();
        var deleted = product.GetPendingEvents().Last().ShouldBeOfType<ProductDeleted>();
        // The relay uses the stored event ID and aggregate ID.
        var createdIdentity = new MessageIdentity(Guid.NewGuid(), product.Id);
        var deletedIdentity = new MessageIdentity(Guid.NewGuid(), product.Id);
        var publishedCreated = await PublishAsync(PublishedFor(created), createdIdentity);
        var publishedDeleted = await PublishAsync(PublishedFor(deleted), deletedIdentity);

        publishedCreated.MessageId.ShouldBe(createdIdentity.MessageId.ToString());
        publishedCreated.CorrelationId.ShouldBe(createdIdentity.CorrelationId.ToString());
        publishedDeleted.MessageId.ShouldBe(deletedIdentity.MessageId.ToString());
        publishedDeleted.CorrelationId.ShouldBe(deletedIdentity.CorrelationId.ToString());

        using var verifier = new PactVerifier("Admin", new PactVerifierConfig { Outputters = [new XunitPactOutput(output)] });
        verifier
            // PactNet 5.0.1 needs an HTTP endpoint before message scenarios. See https://github.com/pact-foundation/pact-net/issues/530.
            .WithHttpEndpoint(new Uri("http://localhost"))
            .WithMessages(scenarios => scenarios
                .Add("a product created message", builder => Scenario(builder, publishedCreated))
                .Add("a product deleted message", builder => Scenario(builder, publishedDeleted)))
            .WithFileSource(PactFiles.Committed("Cashier", "Admin"))
            .Verify();
    }

    private static void Scenario(PactNet.Verifier.Messaging.IMessageScenarioBuilder builder, Published published) => builder
        .WithMetadata(new Dictionary<string, string>
        {
            ["exchange"] = published.Exchange,
            ["routingKey"] = published.RoutingKey,
        })
        .WithContent(() => JsonSerializer.Deserialize<JsonElement>(published.Body));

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

    private static IBusMessage PublishedFor(Event @event)
        => new AdminOutboxMapper().Map(@event).ShouldBeOfType<OutboxMapping.Publish>().Message;
}
