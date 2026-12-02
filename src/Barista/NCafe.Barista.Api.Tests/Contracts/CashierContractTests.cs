using System.Text;
using System.Text.Json;
using FakeItEasy;
using MediatR;
using Microsoft.AspNetCore.SignalR;
using NCafe.Barista.Api.Hubs;
using NCafe.Barista.Api.Messaging;
using NCafe.Barista.Domain.Commands;
using NCafe.Barista.Domain.Messages;
using NCafe.Contracts;
using NCafe.Infrastructure.MessageBrokers.RabbitMQ;
using PactNet;
using Xunit.Abstractions;
using OrderItem = NCafe.Barista.Domain.Messages.OrderItem;

namespace NCafe.Barista.Api.Tests.Contracts;

public sealed class CashierContractTests(ITestOutputHelper output)
{
    // One test writes every interaction for the pair. The provider uses the same descriptions.
    internal const string OrderPlaced = "an order placed message";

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
            var mediator = A.Fake<IMediator>();
            A.CallTo(() => mediator.Send(A<PlaceOrder>._, CancellationToken.None)).Returns(new PlaceOrderResult.Placed(0));
            var hub = A.Fake<IHubContext<OrderHub>>();
            A.CallTo(() => hub.Clients.All).Returns(A.Fake<IClientProxy>());
            var subscriber = new OrderPlacedSubscriber(mediator, hub);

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

            var expectedItem = new Domain.Commands.OrderItem(example.OrderItems[0].ProductId, "Latte", 2, 3.5m);
            A.CallTo(() => mediator.Send(A<PlaceOrder>.That.Matches(command =>
                    command.Id == example.Id && command.Customer == "Ada" &&
                    command.OrderItems.SequenceEqual(new[] { expectedItem })), CancellationToken.None))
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
}
