using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NCafe.Admin.Domain.Entities;
using NCafe.Admin.Domain.Events;
using NCafe.Admin.Domain.Messages;
using NCafe.Contracts;
using NCafe.Core.Domain;
using NCafe.Core.MessageBus;
using NCafe.Infrastructure.MessageBrokers.RabbitMQ;
using PactNet.Verifier;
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
        var product = new Product(Guid.NewGuid(), "Mocha", "Chocolate and espresso", 4m);
        var created = product.GetPendingEvents().Single().ShouldBeOfType<ProductCreated>();
        product.Change("Mocha", "Dark chocolate and espresso", 4.5m);
        var changed = product.GetPendingEvents().Last().ShouldBeOfType<ProductChanged>();
        product.Delete();
        var deleted = product.GetPendingEvents().Last().ShouldBeOfType<ProductDeleted>();
        // The relay uses the stored event ID and aggregate ID.
        var createdIdentity = new MessageIdentity(Guid.NewGuid(), product.Id);
        var changedIdentity = new MessageIdentity(Guid.NewGuid(), product.Id);
        var deletedIdentity = new MessageIdentity(Guid.NewGuid(), product.Id);
        var publishedCreated = await PublishCapture.PublishAsync(Configuration, PublishedFor(created), createdIdentity);
        var publishedChanged = await PublishCapture.PublishAsync(Configuration, PublishedFor(changed), changedIdentity);
        var publishedDeleted = await PublishCapture.PublishAsync(Configuration, PublishedFor(deleted), deletedIdentity);

        publishedCreated.MessageId.ShouldBe(createdIdentity.MessageId.ToString());
        publishedCreated.CorrelationId.ShouldBe(createdIdentity.CorrelationId.ToString());
        publishedChanged.MessageId.ShouldBe(changedIdentity.MessageId.ToString());
        publishedChanged.CorrelationId.ShouldBe(changedIdentity.CorrelationId.ToString());
        publishedDeleted.MessageId.ShouldBe(deletedIdentity.MessageId.ToString());
        publishedDeleted.CorrelationId.ShouldBe(deletedIdentity.CorrelationId.ToString());

        PactFiles.VerifyExclusively(() =>
        {
            using var verifier = new PactVerifier("Admin", new PactVerifierConfig { Outputters = [new XunitPactOutput(output)] });
            verifier
                // PactNet 5.0.1 needs an HTTP endpoint before message scenarios. See https://github.com/pact-foundation/pact-net/issues/530.
                .WithHttpEndpoint(new Uri("http://localhost"))
                .WithMessages(scenarios => scenarios
                    .Add("a product created message", builder => Scenario(builder, publishedCreated))
                    .Add("a product changed message", builder => Scenario(builder, publishedChanged))
                    .Add("a product deleted message", builder => Scenario(builder, publishedDeleted)))
                .WithFileSource(PactFiles.Committed("Cashier", "Admin"))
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
        => new AdminOutboxMapper().Map(@event).ShouldBeOfType<OutboxMapping.Publish>().Message;
}
