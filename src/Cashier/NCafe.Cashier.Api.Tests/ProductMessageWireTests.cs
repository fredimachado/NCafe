using System.Text;
using System.Text.Json;
using NCafe.Cashier.Domain.Messages;
using NCafe.Infrastructure.MessageBrokers.RabbitMQ;
using Shouldly;

namespace NCafe.Cashier.Api.Tests;

// The consumer dead-letters a body it cannot deserialize without calling its handler
// (RabbitMqConsumerTests.MalformedBody_IsDeadLetteredWithoutCallingHandler), so a product message without Version never
// reaches the catalog. Bound as 0 instead, it would be ordered as Admin's first revision: an Id-only delete would write
// a v0 tombstone hiding the real create, and a change would be acknowledged as stale.
public class ProductMessageWireTests
{
    private const string Id = "3f2504e0-4f89-11d3-9a0c-0305e82c3301";
    private const string Details = $$"""
        "Id":"{{Id}}","Name":"Latte","Description":"","Price":3.5
        """;

    public static TheoryData<Type, string> BodiesWithoutVersion => new()
    {
        { typeof(ProductCreatedMessage), $"{{{Details}}}" },
        { typeof(ProductChangedMessage), $"{{{Details}}}" },
        { typeof(ProductDeletedMessage), $$"""{"Id":"{{Id}}"}""" },
    };

    [Theory]
    [MemberData(nameof(BodiesWithoutVersion))]
    public void ProductMessageWithoutVersion_IsRejectedAtDeserialization(Type messageType, string body)
    {
        Should.Throw<JsonException>(() => RabbitMqWireFormat.Deserialize(Encoding.UTF8.GetBytes(body), messageType));
    }

    [Theory]
    [MemberData(nameof(BodiesWithoutVersion))]
    public void ProductMessageWithVersion_Deserializes(Type messageType, string body)
    {
        var withVersion = body.Insert(body.Length - 1, ""","Version":2""");

        var message = RabbitMqWireFormat.Deserialize(Encoding.UTF8.GetBytes(withVersion), messageType);

        message.ShouldBeOfType(messageType);
        message.ShouldBe(messageType.Name switch
        {
            nameof(ProductCreatedMessage) => new ProductCreatedMessage(Guid.Parse(Id), "Latte", "", 3.5m, 2),
            nameof(ProductChangedMessage) => new ProductChangedMessage(Guid.Parse(Id), "Latte", "", 3.5m, 2),
            _ => (object)new ProductDeletedMessage(Guid.Parse(Id), 2),
        });
    }
}
