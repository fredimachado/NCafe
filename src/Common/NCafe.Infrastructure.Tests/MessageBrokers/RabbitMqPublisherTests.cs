using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using NCafe.Core.MessageBus;
using NCafe.Infrastructure.MessageBrokers.RabbitMQ;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using RabbitMQ.Client.Exceptions;
using Shouldly;

namespace NCafe.Infrastructure.Tests.MessageBrokers;

// Tests in one class run one at a time, so P7 can pause this class's own broker.
public sealed class RabbitMqPublisherTests(RabbitMqBrokerFixture broker) : IClassFixture<RabbitMqBrokerFixture>
{
    private const string RoutingKey = "test_message";
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);
    private readonly string _exchange = $"exchange-{Guid.NewGuid():N}";

    [Fact]
    public async Task Publish_WithNoBoundQueue_IsReturnedAsUnroutable()
    {
        using var host = await StartPublisherHostAsync();
        var publisher = host.Services.GetRequiredService<RabbitMqPublisher>();

        var error = await Should.ThrowAsync<PublishReturnException>(
            () => publisher.Publish(new TestMessage(Guid.NewGuid()), NewIdentity(), Timeout, CancellationToken.None));

        error.IsReturn.ShouldBeTrue();
    }

    [Fact]
    public async Task Publish_NackedByBroker_Throws()
    {
        using var host = await StartPublisherHostAsync();
        await using var connection = await broker.ConnectAsync();
        // With confirms, the pre-fill publish below returns only once the broker has enqueued it, so the queue is full
        // before the count is read and before the publisher under test publishes.
        await using var channel = await connection.CreateChannelAsync(
            new CreateChannelOptions(publisherConfirmationsEnabled: true, publisherConfirmationTrackingEnabled: true));
        // A quorum queue with the same arguments accepted two publishes before nacking, so this one is classic.
        var queue = await channel.QueueDeclareAsync("", durable: false, exclusive: true, autoDelete: true,
            arguments: new Dictionary<string, object?>
            {
                ["x-queue-type"] = "classic",
                ["x-max-length"] = 1,
                ["x-overflow"] = "reject-publish",
            });
        await RabbitMqTopology.DeclareExchangeAsync(channel, _exchange, CancellationToken.None);
        await channel.QueueBindAsync(queue.QueueName, _exchange, RoutingKey);
        await channel.BasicPublishAsync("", queue.QueueName, mandatory: true, new BasicProperties(), new byte[] { 1 });
        (await channel.MessageCountAsync(queue.QueueName)).ShouldBe(1u);
        var publisher = host.Services.GetRequiredService<RabbitMqPublisher>();

        var error = await Should.ThrowAsync<PublishException>(
            () => publisher.Publish(new TestMessage(Guid.NewGuid()), NewIdentity(), Timeout, CancellationToken.None));

        error.IsReturn.ShouldBeFalse();
    }

    [Fact]
    public async Task Publish_SetsMessageIdAndCorrelationIdFromIdentity()
    {
        using var host = await StartPublisherHostAsync();
        await using var receiver = await BindReceiverAsync();
        var identity = NewIdentity();

        await host.Services.GetRequiredService<RabbitMqPublisher>()
            .Publish(new TestMessage(Guid.NewGuid()), identity, Timeout, CancellationToken.None);

        var delivery = await receiver.Received.WaitAsync(Timeout);
        delivery.MessageId.ShouldBe(identity.MessageId.ToString());
        delivery.CorrelationId.ShouldBe(identity.CorrelationId.ToString());
    }

    [Fact]
    public async Task Publish_ThroughBaseType_SerializesRuntimeType()
    {
        using var host = await StartPublisherHostAsync();
        await using var receiver = await BindReceiverAsync();
        var message = new TestMessage(Guid.NewGuid());

        await host.Services.GetRequiredService<RabbitMqPublisher>()
            .Publish((IBusMessage)message, NewIdentity(), Timeout, CancellationToken.None);

        var delivery = await receiver.Received.WaitAsync(Timeout);
        delivery.RoutingKey.ShouldBe(RoutingKey);
        delivery.Body.ShouldBe(JsonSerializer.SerializeToUtf8Bytes(message, message.GetType()));
    }

    [Fact]
    public async Task Publish_OnUnresponsiveBroker_FailsWithinTimeout()
    {
        using var host = await StartPublisherHostAsync();
        var publisher = host.Services.GetRequiredService<RabbitMqPublisher>();
        await broker.PauseAsync();
        try
        {
            // The 15 s guard sits below RabbitMQ.Client's 20 s continuation timeout, so only a bounded attempt passes.
            await Should.ThrowAsync<TimeoutException>(
                    () => publisher.Publish(new TestMessage(Guid.NewGuid()), NewIdentity(), TimeSpan.FromSeconds(2), CancellationToken.None))
                .WaitAsync(TimeSpan.FromSeconds(15));
        }
        finally
        {
            await broker.UnpauseAsync();
        }
    }

    private static MessageIdentity NewIdentity() => new(Guid.NewGuid(), Guid.NewGuid());

    private async Task<IHost> StartPublisherHostAsync()
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Configuration.Sources.Clear();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:rabbitmq"] = broker.ConnectionString,
            ["RabbitMq:ExchangeName"] = _exchange,
        });
        builder.AddRabbitMQClient("rabbitmq");
        builder.Services.AddRabbitMqPublisher(builder.Configuration);
        var host = builder.Build();
        await host.StartAsync();
        // Resolving the publisher opens the broker connection.
        host.Services.GetRequiredService<RabbitMqPublisher>();
        return host;
    }

    private async Task<Receiver> BindReceiverAsync()
    {
        var connection = await broker.ConnectAsync();
        var channel = await connection.CreateChannelAsync();
        var queue = await channel.QueueDeclareAsync("", durable: false, exclusive: true, autoDelete: true);
        await RabbitMqTopology.DeclareExchangeAsync(channel, _exchange, CancellationToken.None);
        await channel.QueueBindAsync(queue.QueueName, _exchange, RoutingKey);
        var received = new TaskCompletionSource<Delivery>(TaskCreationOptions.RunContinuationsAsynchronously);
        var consumer = new AsyncEventingBasicConsumer(channel);
        consumer.ReceivedAsync += (_, delivery) =>
        {
            // The body's memory is only valid inside this callback.
            received.TrySetResult(new Delivery(delivery.RoutingKey, delivery.BasicProperties.MessageId,
                delivery.BasicProperties.CorrelationId, delivery.Body.ToArray()));
            return Task.CompletedTask;
        };
        await channel.BasicConsumeAsync(queue.QueueName, autoAck: true, consumer);
        return new Receiver(connection, channel, received.Task);
    }

    private sealed record Receiver(IConnection Connection, IChannel Channel, Task<Delivery> Received) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            await Channel.DisposeAsync();
            await Connection.DisposeAsync();
        }
    }

    private sealed record Delivery(string RoutingKey, string? MessageId, string? CorrelationId, byte[] Body);

    private sealed record TestMessage(Guid Id) : IBusMessage;
}
