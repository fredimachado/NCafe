using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using NCafe.Core.MessageBus;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using RabbitMQ.Client.Exceptions;
using Shouldly;
using Testcontainers.RabbitMq;

namespace NCafe.Infrastructure.Tests.MessageBrokers;

public sealed class RabbitMqConsumerTests(RabbitMqBrokerFixture broker) : IClassFixture<RabbitMqBrokerFixture>
{
    private const string RoutingKey = "test_message";
    private readonly string _exchange = $"exchange-{Guid.NewGuid():N}";
    private readonly string _queuePrefix = $"service-{Guid.NewGuid():N}";
    private string Queue => $"{_queuePrefix}.{_exchange}.{RoutingKey}";
    private string DeadLetterQueue => $"{Queue}.dead-letter";

    [Fact]
    public async Task MessagePublishedWhileConsumerIsStopped_IsDeliveredAfterRestart()
    {
        using (var first = CreateConsumerHost())
        {
            await first.StartAsync();
            await first.StopAsync();
        }

        var message = new TestMessage(Guid.NewGuid());
        using (var publisher = CreateHost())
        {
            await publisher.StartAsync();
            await publisher.Services.GetRequiredService<IBusPublisher>().Publish(message);
            await publisher.StopAsync();
        }

        var received = new TaskCompletionSource<TestMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var restarted = CreateConsumerHost(message =>
        {
            received.TrySetResult(message);
            return Task.CompletedTask;
        });
        await restarted.StartAsync();

        var delivered = await received.Task.WaitAsync(TimeSpan.FromSeconds(30));
        delivered.ShouldBe(message);
        await restarted.StopAsync();
    }

    [Fact]
    public async Task PublishedMessage_IsPersistent()
    {
        using var publisher = CreateHost();
        await publisher.StartAsync();
        await using var channel = await publisher.Services.GetRequiredService<IConnection>().CreateChannelAsync();
        var queue = await channel.QueueDeclareAsync("", durable: false, exclusive: true, autoDelete: true);
        await channel.QueueBindAsync(queue.QueueName, _exchange, RoutingKey);

        var received = new TaskCompletionSource<DeliveryModes>(TaskCreationOptions.RunContinuationsAsynchronously);
        var consumer = new AsyncEventingBasicConsumer(channel);
        consumer.ReceivedAsync += (_, delivery) =>
        {
            received.TrySetResult(delivery.BasicProperties.DeliveryMode);
            return Task.CompletedTask;
        };
        await channel.BasicConsumeAsync(queue.QueueName, autoAck: true, consumer);

        await publisher.Services.GetRequiredService<IBusPublisher>().Publish(new TestMessage(Guid.NewGuid()));

        var deliveryMode = await received.Task.WaitAsync(TimeSpan.FromSeconds(30));
        deliveryMode.ShouldBe(DeliveryModes.Persistent);
        await publisher.StopAsync();
    }

    [Fact]
    public async Task Queue_IsADurableQuorumQueueWithDeadLetterQueue()
    {
        using var host = CreateConsumerHost();
        await host.StartAsync();
        await using var connection = await broker.ConnectAsync();
        await using var channel = await connection.CreateChannelAsync();

        await channel.QueueDeclarePassiveAsync(Queue);
        await channel.QueueDeclarePassiveAsync(DeadLetterQueue);
        await channel.QueueDeclareAsync(DeadLetterQueue, durable: true, exclusive: false, autoDelete: false,
            arguments: new Dictionary<string, object?> { ["x-queue-type"] = "quorum" });
        await channel.QueueDeclareAsync(Queue, durable: true, exclusive: false, autoDelete: false,
            arguments: new Dictionary<string, object?>
            {
                ["x-queue-type"] = "quorum",
                ["x-dead-letter-exchange"] = "",
                ["x-dead-letter-routing-key"] = DeadLetterQueue,
                ["x-dead-letter-strategy"] = "at-least-once",
                ["x-overflow"] = "reject-publish",
            });
        await host.StopAsync();
    }

    [Fact]
    public async Task MissingQueuePrefix_StopsStartup()
    {
        using var host = CreateConsumerHost(includeQueuePrefix: false);

        await Should.ThrowAsync<OptionsValidationException>(() => host.StartAsync());
    }

    [Fact]
    public async Task SubscriptionFailure_StopsStartup()
    {
        await using var connection = await broker.ConnectAsync();
        await using var channel = await connection.CreateChannelAsync();
        await channel.QueueDeclareAsync(Queue, durable: true, exclusive: false, autoDelete: false,
            arguments: new Dictionary<string, object?> { ["x-queue-type"] = "classic" });
        using var host = CreateConsumerHost();

        var error = await Should.ThrowAsync<OperationInterruptedException>(() => host.StartAsync());
        var reason = error.ShutdownReason.ShouldNotBeNull();
        ((int)reason.ReplyCode).ShouldBe(Constants.PreconditionFailed);
    }

    private IHost CreateConsumerHost(Func<TestMessage, Task>? handler = null, bool includeQueuePrefix = true)
    {
        var host = CreateHost(consume: true, queuePrefix: includeQueuePrefix ? _queuePrefix : null);
        host.Services.GetRequiredService<IMessageSubscriber>()
            .Subscribe<TestMessage>((_, message) => handler?.Invoke(message) ?? Task.CompletedTask);
        return host;
    }

    private IHost CreateHost(bool consume = false, string? queuePrefix = null)
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Configuration.Sources.Clear();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:rabbitmq"] = broker.ConnectionString,
            ["RabbitMq:ExchangeName"] = _exchange,
            ["RabbitMq:InitializeExchange"] = "true",
        });
        if (queuePrefix is not null)
        {
            builder.Configuration["RabbitMq:QueuePrefix"] = queuePrefix;
        }

        builder.AddRabbitMQClient("rabbitmq");
        builder.Services.AddRabbitMqPublisher(builder.Configuration);
        if (consume)
        {
            builder.Services.AddRabbitMqConsumerService(builder.Configuration);
        }

        return builder.Build();
    }

    private sealed record TestMessage(Guid Id) : IBusMessage;
}

public sealed class RabbitMqBrokerFixture : IAsyncLifetime
{
    private readonly RabbitMqContainer _container = new RabbitMqBuilder("rabbitmq:4.4-management").Build();

    public string ConnectionString => _container.GetConnectionString();

    public Task<IConnection> ConnectAsync() => new ConnectionFactory { Uri = new Uri(ConnectionString) }.CreateConnectionAsync();

    public Task InitializeAsync() => _container.StartAsync();

    public Task DisposeAsync() => _container.DisposeAsync().AsTask();
}
