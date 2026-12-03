using System.Text;
using System.Text.Json;
using NCafe.Cashier.Domain.Messages;
using NCafe.Infrastructure.MessageBrokers.RabbitMQ;
using Shouldly;

namespace NCafe.Cashier.Api.Tests;

// The consumer dead-letters a body it cannot deserialize without calling its handler. A progress message without Remake,
// bound as 0 instead, would be applied to the first preparation and could complete an order a remake reopened.
public class ProgressMessageWireTests
{
    private const string Id = "3f2504e0-4f89-11d3-9a0c-0305e82c3301";
    private const string StartedAt = "2026-12-03T09:55:00+00:00";
    private const string PreparedAt = "2026-12-03T10:00:00+00:00";

    public static TheoryData<Type, string> BodiesWithoutRemake => new()
    {
        { typeof(OrderPreparationStartedMessage), $$"""{"Id":"{{Id}}","StartedAt":"{{StartedAt}}"}""" },
        { typeof(OrderPreparedMessage), $$"""{"Id":"{{Id}}","PreparedAt":"{{PreparedAt}}"}""" },
    };

    [Theory]
    [MemberData(nameof(BodiesWithoutRemake))]
    public void ProgressMessageWithoutRemake_IsRejectedAtDeserialization(Type messageType, string body)
    {
        Should.Throw<JsonException>(() => RabbitMqWireFormat.Deserialize(Encoding.UTF8.GetBytes(body), messageType));
    }

    [Theory]
    [MemberData(nameof(BodiesWithoutRemake))]
    public void ProgressMessageWithRemake_Deserializes(Type messageType, string body)
    {
        var withRemake = body.Insert(body.Length - 1, ""","Remake":2""");

        var message = RabbitMqWireFormat.Deserialize(Encoding.UTF8.GetBytes(withRemake), messageType);

        message.ShouldBe(messageType == typeof(OrderPreparedMessage)
            ? new OrderPreparedMessage(Guid.Parse(Id), DateTimeOffset.Parse(PreparedAt), 2)
            : (object)new OrderPreparationStartedMessage(Guid.Parse(Id), DateTimeOffset.Parse(StartedAt), 2));
    }
}
