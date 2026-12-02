using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NCafe.Core.MessageBus;
using NCafe.Infrastructure.MessageBrokers.RabbitMQ;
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

    [Fact]
    public async Task TransientFailure_ThenSuccess_IsAckedAndNotDeadLettered()
    {
        var first = new TestMessage(Guid.NewGuid());
        var second = new TestMessage(Guid.NewGuid());
        var firstSucceeded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondReceived = new TaskCompletionSource<TestMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondAcknowledged = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var attempts = 0;
        var acknowledgements = 0;

        using (var host = CreateConsumerHost(message =>
        {
            if (message == first)
            {
                if (++attempts < 3)
                {
                    throw new TimeoutException();
                }

                firstSucceeded.TrySetResult();
            }
            else
            {
                secondReceived.TrySetResult(message);
            }

            return Task.CompletedTask;
        }, consumerLog: new ConsumerLog((_, message, _) =>
        {
            if (message == "Finished processing message." && ++acknowledgements == 2)
            {
                secondAcknowledged.TrySetResult();
            }
        })))
        {
            await host.StartAsync();
            var publisher = host.Services.GetRequiredService<IBusPublisher>();

            await publisher.Publish(first);
            await firstSucceeded.Task.WaitAsync(TimeSpan.FromSeconds(30));
            attempts.ShouldBe(3);

            await publisher.Publish(second);
            var delivered = await secondReceived.Task.WaitAsync(TimeSpan.FromSeconds(30));
            delivered.ShouldBe(second);
            // Disposing the host can close the channel before the second acknowledgement is sent.
            await secondAcknowledged.Task.WaitAsync(TimeSpan.FromSeconds(30));
            await host.StopAsync();
        }

        await using var connection = await broker.ConnectAsync();
        await using var channel = await connection.CreateChannelAsync();
        (await channel.MessageCountAsync(Queue)).ShouldBe(0u);
        (await channel.MessageCountAsync(DeadLetterQueue)).ShouldBe(0u);
    }

    [Fact]
    public async Task TransientFailure_ExhaustsAttempts_IsDeadLettered()
    {
        var attempts = 0;
        const int maxAttempts = 3;
        using var host = CreateConsumerHost(_ =>
        {
            attempts++;
            throw new TimeoutException();
        }, maxAttempts: maxAttempts);
        await host.StartAsync();
        var message = new TestMessage(Guid.NewGuid());

        await host.Services.GetRequiredService<IBusPublisher>().Publish(message);

        var body = await ReceiveBodyAsync(DeadLetterQueue);
        body.ShouldBe(JsonSerializer.SerializeToUtf8Bytes(message));
        attempts.ShouldBe(maxAttempts);
        await host.StopAsync();
    }

    [Fact]
    public async Task PermanentFailure_IsDeadLetteredWithoutRetry()
    {
        var attempts = 0;
        using var host = CreateConsumerHost(_ =>
        {
            attempts++;
            throw new TestDomainException();
        });
        await host.StartAsync();
        var message = new TestMessage(Guid.NewGuid());

        await host.Services.GetRequiredService<IBusPublisher>().Publish(message);

        var body = await ReceiveBodyAsync(DeadLetterQueue);
        body.ShouldBe(JsonSerializer.SerializeToUtf8Bytes(message));
        attempts.ShouldBe(1);
        await host.StopAsync();
    }

    [Theory]
    [InlineData("{not json")]
    [InlineData("null")]
    public async Task MalformedBody_IsDeadLetteredWithoutCallingHandler(string payload)
    {
        var attempts = 0;
        using var host = CreateConsumerHost(_ =>
        {
            attempts++;
            return Task.CompletedTask;
        });
        await host.StartAsync();
        await using var connection = await broker.ConnectAsync();
        await using var channel = await connection.CreateChannelAsync();
        var original = Encoding.UTF8.GetBytes(payload);

        await channel.BasicPublishAsync(_exchange, RoutingKey, mandatory: true,
            new BasicProperties { MessageId = Guid.NewGuid().ToString("N") }, original);

        var body = await ReceiveBodyAsync(DeadLetterQueue);
        body.ShouldBe(original);
        attempts.ShouldBe(0);
        await host.StopAsync();
    }

    [Fact]
    public async Task StopDuringBackoff_LeavesMessageForRedelivery()
    {
        var firstAttempt = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var backoffStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var backoffCancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var message = new TestMessage(Guid.NewGuid());
        using (var host = CreateConsumerHost(_ =>
        {
            firstAttempt.TrySetResult();
            throw new TimeoutException();
        }, initialDelay: "00:00:10", consumerLog: new ConsumerLog((level, _, exception) =>
        {
            if (level == LogLevel.Warning && exception is TimeoutException)
            {
                backoffStarted.TrySetResult();
            }

            if (level == LogLevel.Debug && exception is OperationCanceledException)
            {
                backoffCancelled.TrySetResult();
            }
        })))
        {
            await host.StartAsync();
            await host.Services.GetRequiredService<IBusPublisher>().Publish(message);
            await firstAttempt.Task.WaitAsync(TimeSpan.FromSeconds(30));
            await backoffStarted.Task.WaitAsync(TimeSpan.FromSeconds(30));
            await host.StopAsync();
            // Let the callback observe cancellation before channel closure can mask an accidental nack.
            await backoffCancelled.Task.WaitAsync(TimeSpan.FromSeconds(30));
        }

        var body = await ReceiveBodyAsync(Queue);
        body.ShouldBe(JsonSerializer.SerializeToUtf8Bytes(message));
        await using var connection = await broker.ConnectAsync();
        await using var channel = await connection.CreateChannelAsync();
        (await channel.MessageCountAsync(DeadLetterQueue)).ShouldBe(0u);
    }

    [Theory]
    [InlineData(0, "00:00:00.010")]
    [InlineData(3, "50.00:00:00")]
    public async Task InvalidRetrySettings_StopMessageConsumerStartup(int maxAttempts, string initialDelay)
    {
        using var host = CreateConsumerHost(maxAttempts: maxAttempts, initialDelay: initialDelay);

        await Should.ThrowAsync<OptionsValidationException>(() => host.StartAsync());
    }

    private async Task<byte[]> ReceiveBodyAsync(string queue)
    {
        await using var connection = await broker.ConnectAsync();
        await using var channel = await connection.CreateChannelAsync();
        var received = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        var consumer = new AsyncEventingBasicConsumer(channel);
        consumer.ReceivedAsync += (_, delivery) =>
        {
            received.TrySetResult(delivery.Body.ToArray());
            return Task.CompletedTask;
        };
        await channel.BasicConsumeAsync(queue, autoAck: true, consumer);
        return await received.Task.WaitAsync(TimeSpan.FromSeconds(30));
    }

    private IHost CreateConsumerHost(
        Func<TestMessage, Task>? handler = null, bool includeQueuePrefix = true,
        int maxAttempts = 3, string initialDelay = "00:00:00.010", ConsumerLog? consumerLog = null)
    {
        var host = CreateHost(consume: true, queuePrefix: includeQueuePrefix ? _queuePrefix : null,
            maxAttempts: maxAttempts, initialDelay: initialDelay, consumerLog: consumerLog);
        host.Services.GetRequiredService<IMessageSubscriber>()
            .Subscribe<TestMessage>((_, message) => handler?.Invoke(message) ?? Task.CompletedTask);
        return host;
    }

    private IHost CreateHost(
        bool consume = false, string? queuePrefix = null,
        int maxAttempts = 3, string initialDelay = "00:00:00.010", ConsumerLog? consumerLog = null)
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Configuration.Sources.Clear();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:rabbitmq"] = broker.ConnectionString,
            ["RabbitMq:ExchangeName"] = _exchange,
            ["RabbitMq:InitializeExchange"] = "true",
            ["RabbitMq:Retry:MaxAttempts"] = maxAttempts.ToString(CultureInfo.InvariantCulture),
            ["RabbitMq:Retry:InitialDelay"] = initialDelay,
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

        if (consumerLog is not null)
        {
            builder.Services.AddSingleton<ILogger<RabbitMqConsumerService>>(consumerLog);
        }

        return builder.Build();
    }

    private sealed class ConsumerLog(Action<LogLevel, string, Exception?> onLog) : ILogger<RabbitMqConsumerService>
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) => onLog(logLevel, formatter(state, exception), exception);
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
