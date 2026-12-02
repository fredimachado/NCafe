using System.Text;
using System.Text.Json;
using NCafe.Core.MessageBus;
using NCafe.Infrastructure.MessageBrokers.RabbitMQ;
using Shouldly;

namespace NCafe.Infrastructure.Tests.MessageBrokers;

public sealed class RabbitMqWireFormatTests
{
    [Fact]
    public void RoutingKey_IsTheSnakeCaseTypeName()
    {
        RabbitMqWireFormat.RoutingKey(typeof(PlacedSampleMessage)).ShouldBe("placed_sample_message");
    }

    [Fact]
    public void SubscribeExchange_PrefersTheMessageAttribute()
    {
        RabbitMqWireFormat.SubscribeExchange(typeof(PlacedSampleMessage), "barista").ShouldBe("cashier");
    }

    [Fact]
    public void SubscribeExchange_WithoutAttribute_UsesTheConfiguredExchange()
    {
        RabbitMqWireFormat.SubscribeExchange(typeof(UnattributedMessage), "barista").ShouldBe("barista");
    }

    [Fact]
    public void Serialize_ThroughTheInterface_WritesTheRuntimeType()
    {
        IBusMessage message = new PlacedSampleMessage(Guid.NewGuid(), "x");

        using var document = JsonDocument.Parse(RabbitMqWireFormat.Serialize(message));

        document.RootElement.GetProperty("Id").GetGuid().ShouldBe(((PlacedSampleMessage)message).Id);
        document.RootElement.GetProperty("Name").GetString().ShouldBe("x");
    }

    [Fact]
    public void Deserialize_ReadsWhatSerializeWrote()
    {
        var message = new PlacedSampleMessage(Guid.NewGuid(), "x");

        RabbitMqWireFormat.Deserialize(RabbitMqWireFormat.Serialize(message), typeof(PlacedSampleMessage))
            .ShouldBe(message);
    }

    [Fact]
    public void Deserialize_IsCaseSensitive()
    {
        var body = Encoding.UTF8.GetBytes($$"""{"id":"{{Guid.NewGuid()}}","name":"x"}""");

        RabbitMqWireFormat.Deserialize(body, typeof(PlacedSampleMessage))
            .ShouldBeOfType<PlacedSampleMessage>().Name.ShouldBeNull();
    }

    [Fact]
    public void Deserialize_NullLiteral_ThrowsJsonException()
    {
        Should.Throw<JsonException>(() => RabbitMqWireFormat.Deserialize("null"u8, typeof(PlacedSampleMessage)));
    }

    [Message("cashier")]
    private sealed record PlacedSampleMessage(Guid Id, string Name) : IBusMessage;

    private sealed record UnattributedMessage : IBusMessage;
}
