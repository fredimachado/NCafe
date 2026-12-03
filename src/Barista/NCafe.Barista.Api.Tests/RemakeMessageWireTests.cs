using System.Text;
using System.Text.Json;
using NCafe.Barista.Domain.Messages;
using NCafe.Infrastructure.MessageBrokers.RabbitMQ;
using Shouldly;

namespace NCafe.Barista.Api.Tests;

// The consumer dead-letters a body it cannot deserialize without calling its handler. A remake request without Remake,
// bound as 0 instead, would reach RemakeOrder and be refused only by its guard.
public class RemakeMessageWireTests
{
    private const string Id = "3f2504e0-4f89-11d3-9a0c-0305e82c3301";
    private const string WithoutRemake = $$"""{"Id":"{{Id}}","RequestedAt":"2026-12-03T10:10:00+00:00"}""";

    [Fact]
    public void RemakeRequestWithoutRemake_IsRejectedAtDeserialization()
    {
        Should.Throw<JsonException>(() =>
            RabbitMqWireFormat.Deserialize(Encoding.UTF8.GetBytes(WithoutRemake), typeof(OrderRemakeRequestedMessage)));
    }

    [Fact]
    public void RemakeRequestWithRemake_Deserializes()
    {
        var withRemake = WithoutRemake.Insert(WithoutRemake.Length - 1, ""","Remake":2""");

        var message = RabbitMqWireFormat.Deserialize(Encoding.UTF8.GetBytes(withRemake), typeof(OrderRemakeRequestedMessage));

        message.ShouldBe(new OrderRemakeRequestedMessage(Guid.Parse(Id), 2, DateTimeOffset.Parse("2026-12-03T10:10:00+00:00")));
    }
}
