using System.Text;
using System.Text.Json;
using NCafe.Contracts;
using NCafe.Core.MessageBus;
using NCafe.Infrastructure.MessageBrokers.RabbitMQ;
using PactNet;

namespace NCafe.Cashier.Api.Tests.Contracts;

internal static class MessageExpectations
{
    // Declares one interaction from the example, then hands the body PactNet generates to the real handler, read as the
    // consumer reads a delivery.
    public static Task Expect<T>(IMessagePactBuilderV4 pact, string description, T example, Func<T, Task> handle)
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
