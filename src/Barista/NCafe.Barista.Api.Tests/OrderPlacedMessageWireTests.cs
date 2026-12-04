using System.Text;
using System.Text.Json;
using NCafe.Barista.Domain.Messages;
using NCafe.Infrastructure.MessageBrokers.RabbitMQ;
using Shouldly;

namespace NCafe.Barista.Api.Tests;

// The consumer dead-letters a body it cannot deserialize without calling its handler. A placed order without
// OrderItems, bound as null instead, would reach the handler and fail there.
public class OrderPlacedMessageWireTests
{
    private const string Id = "6f9619ff-8b86-d011-b42d-00c04fc964ff";
    private const string ProductId = "3f2504e0-4f89-11d3-9a0c-0305e82c3301";
    private const string WithoutOrderItems = $$"""{"Id":"{{Id}}","CustomerName":"Ada"}""";

    [Fact]
    public void OrderPlacedWithoutOrderItems_IsRejectedAtDeserialization()
    {
        Should.Throw<JsonException>(() =>
            RabbitMqWireFormat.Deserialize(Encoding.UTF8.GetBytes(WithoutOrderItems), typeof(OrderPlacedMessage)));
    }

    [Fact]
    public void OrderPlacedWithOrderItems_Deserializes()
    {
        var withOrderItems = WithoutOrderItems.Insert(WithoutOrderItems.Length - 1,
            $$""","OrderItems":[{"ProductId":"{{ProductId}}","Name":"Latte","Quantity":2,"Price":3.5}]""");

        var message = (OrderPlacedMessage)RabbitMqWireFormat.Deserialize(
            Encoding.UTF8.GetBytes(withOrderItems), typeof(OrderPlacedMessage));

        (message.Id, message.CustomerName).ShouldBe((Guid.Parse(Id), "Ada"));
        message.OrderItems.ShouldBe([new OrderItem(Guid.Parse(ProductId), "Latte", 2, 3.5m)]);
    }
}
