using System.Text;
using System.Text.Json;
using FakeItEasy;
using MediatR;
using NCafe.Cashier.Api.Messaging;
using NCafe.Cashier.Domain.Commands;
using NCafe.Cashier.Domain.Messages;
using NCafe.Contracts;
using NCafe.Core.MessageBus;
using NCafe.Infrastructure.MessageBrokers.RabbitMQ;
using PactNet;
using Xunit.Abstractions;

namespace NCafe.Cashier.Api.Tests.Contracts;

public sealed class AdminContractTests(ITestOutputHelper output)
{
    // One test writes every interaction for the pair. The provider uses the same descriptions.
    internal const string ProductCreated = "a product created message";
    internal const string ProductDeleted = "a product deleted message";

    private static readonly Guid ProductId = Guid.Parse("3f2504e0-4f89-11d3-9a0c-0305e82c3301");

    [Fact]
    public async Task ExpectedMessages_AreHandled_AndMatchTheCommittedContract()
    {
        PactFiles.RequireUsageTrackingDisabled();
        var directory = new DirectoryInfo(Path.Combine(Path.GetTempPath(), "ncafe-pacts", Guid.NewGuid().ToString("N")));
        try
        {
            var config = new PactConfig { PactDir = directory.FullName, Outputters = [new XunitPactOutput(output)] };
            var pact = Pact.V4("Cashier", "Admin", config).WithMessageInteractions();
            var mediator = A.Fake<IMediator>();
            var subscriber = new ProductMessagesSubscriber(mediator);

            await Expect<ProductCreatedMessage>(pact, ProductCreated, new ProductCreatedMessage(ProductId, "Latte", 3.5m), subscriber.Handle);
            await Expect<ProductDeletedMessage>(pact, ProductDeleted, new ProductDeletedMessage(ProductId), subscriber.Handle);

            A.CallTo(() => mediator.Send(new AddProductToCatalog(ProductId, "Latte", 3.5m), A<CancellationToken>._))
                .MustHaveHappenedOnceExactly();
            A.CallTo(() => mediator.Send(new RemoveProductFromCatalog(ProductId), A<CancellationToken>._))
                .MustHaveHappenedOnceExactly();

            var committed = PactFiles.Committed("Cashier", "Admin");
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

    private static Task Expect<T>(IMessagePactBuilderV4 pact, string description, T example, Func<T, Task> handle)
        where T : class, IBusMessage
    {
        var exampleBody = JsonSerializer.Deserialize<JsonElement>(RabbitMqWireFormat.Serialize(example));
        return pact.ExpectsToReceive(description)
            .WithMetadata("exchange", RabbitMqWireFormat.SubscribeExchange(typeof(T), configuredExchange: null))
            .WithMetadata("routingKey", RabbitMqWireFormat.RoutingKey(typeof(T)))
            .WithJsonContent(PactFiles.BodyExpectation(exampleBody))
            .VerifyAsync<JsonElement>(body => handle((T)RabbitMqWireFormat.Deserialize(
                Encoding.UTF8.GetBytes(body.GetRawText()), typeof(T))));
    }
}
