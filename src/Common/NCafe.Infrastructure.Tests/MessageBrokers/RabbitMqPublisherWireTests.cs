using FakeItEasy;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NCafe.Core.MessageBus;
using NCafe.Infrastructure.MessageBrokers.RabbitMQ;
using RabbitMQ.Client;
using Shouldly;

namespace NCafe.Infrastructure.Tests.MessageBrokers;

public sealed class RabbitMqPublisherWireTests
{
    [Fact]
    public async Task Publish_AttributedMessage_GoesToTheConfiguredExchange()
    {
        var published = await Publish(new PlacedSampleMessage(Guid.NewGuid(), "x"));

        published.Exchange.ShouldBe("cashier");
    }

    [Fact]
    public async Task Publish_SendsTheSerializedBodyUnderTheTypeRoutingKey()
    {
        var message = new PlacedSampleMessage(Guid.NewGuid(), "x");

        var published = await Publish(message);

        published.RoutingKey.ShouldBe("placed_sample_message");
        published.Body.ShouldBe(RabbitMqWireFormat.Serialize(message));
    }

    private static async Task<Published> Publish(PlacedSampleMessage message)
    {
        var connection = A.Fake<IConnection>();
        var channel = A.Fake<IChannel>();
        A.CallTo(() => connection.CreateChannelAsync(A<CreateChannelOptions?>._, A<CancellationToken>._))
            .Returns(Task.FromResult(channel));
        Published? published = null;
        A.CallTo(() => channel.BasicPublishAsync(A<string>._, A<string>._, A<bool>._, A<BasicProperties>._,
                A<ReadOnlyMemory<byte>>._, A<CancellationToken>._))
            .Invokes((string exchange, string routingKey, bool _, BasicProperties _, ReadOnlyMemory<byte> body, CancellationToken _) =>
                published = new Published(exchange, routingKey, body.ToArray()));
        var publisher = new RabbitMqPublisher(connection, Options.Create(new RabbitMqSettings { ExchangeName = "cashier" }),
            NullLogger<RabbitMqPublisher>.Instance);

        await publisher.Publish(message, new MessageIdentity(Guid.NewGuid(), message.Id), TimeSpan.FromSeconds(30), CancellationToken.None);
        return published.ShouldNotBeNull();
    }

    private sealed record Published(string Exchange, string RoutingKey, byte[] Body);

    [Message("barista")]
    private sealed record PlacedSampleMessage(Guid Id, string Name) : IBusMessage;
}
