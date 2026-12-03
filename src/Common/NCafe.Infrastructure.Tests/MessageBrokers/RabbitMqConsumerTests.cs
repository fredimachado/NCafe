using System.Collections.Concurrent;
using System.Diagnostics;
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
            await PublishAsync(publisher, message);
            await publisher.StopAsync();
        }

        var received = new TaskCompletionSource<TestMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var restarted = CreateConsumerHost((_, message) =>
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
        await RabbitMqTopology.DeclareExchangeAsync(channel, _exchange, CancellationToken.None);
        await channel.QueueBindAsync(queue.QueueName, _exchange, RoutingKey);

        var received = new TaskCompletionSource<DeliveryModes>(TaskCreationOptions.RunContinuationsAsynchronously);
        var consumer = new AsyncEventingBasicConsumer(channel);
        consumer.ReceivedAsync += (_, delivery) =>
        {
            received.TrySetResult(delivery.BasicProperties.DeliveryMode);
            return Task.CompletedTask;
        };
        await channel.BasicConsumeAsync(queue.QueueName, autoAck: true, consumer);

        await PublishAsync(publisher, new TestMessage(Guid.NewGuid()));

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
        var sentinel = new TestMessage(Guid.NewGuid());
        var firstSucceeded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondReceived = new TaskCompletionSource<TestMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        var sentinelReceived = new TaskCompletionSource<TestMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        var finishSentinel = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var draining = Signal();
        var scopes = new List<AttemptScopeMarker>();

        using (var host = CreateConsumerHost(async (services, message) =>
        {
            if (message == first)
            {
                scopes.Add(services.GetRequiredService<AttemptScopeMarker>());
                if (scopes.Count < 3)
                {
                    throw new TimeoutException();
                }

                firstSucceeded.TrySetResult();
            }
            else if (message == second)
            {
                secondReceived.TrySetResult(message);
            }
            else
            {
                sentinelReceived.TrySetResult(message);
                await finishSentinel.Task.WaitAsync(TimeSpan.FromSeconds(30));
            }
        }, consumerLog: Draining(draining)))
        {
            await host.StartAsync();

            await PublishAsync(host, first);
            await firstSucceeded.Task.WaitAsync(TimeSpan.FromSeconds(30));
            scopes.Count.ShouldBe(3);
            scopes.Distinct().Count().ShouldBe(3);

            await PublishAsync(host, second);
            var delivered = await secondReceived.Task.WaitAsync(TimeSpan.FromSeconds(30));
            delivered.ShouldBe(second);
            // At prefetch 1 the broker delivers the sentinel only after the second message is settled.
            await PublishAsync(host, sentinel);
            (await sentinelReceived.Task.WaitAsync(TimeSpan.FromSeconds(30))).ShouldBe(sentinel);
            var stop = host.StopAsync();
            await draining.Task.WaitAsync(TimeSpan.FromSeconds(30));
            finishSentinel.SetResult();
            await stop;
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
        using var host = CreateConsumerHost((_, _) =>
        {
            attempts++;
            throw new TimeoutException();
        }, maxAttempts: maxAttempts);
        await host.StartAsync();
        var message = new TestMessage(Guid.NewGuid());

        await PublishAsync(host, message);

        var body = await ReceiveBodyAsync(DeadLetterQueue);
        body.ShouldBe(JsonSerializer.SerializeToUtf8Bytes(message));
        attempts.ShouldBe(maxAttempts);
        await host.StopAsync();
    }

    [Fact]
    public async Task PermanentFailure_IsDeadLetteredWithoutRetry()
    {
        var attempts = 0;
        using var host = CreateConsumerHost((_, _) =>
        {
            attempts++;
            throw new TestDomainException();
        });
        await host.StartAsync();
        var message = new TestMessage(Guid.NewGuid());

        await PublishAsync(host, message);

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
        using var host = CreateConsumerHost((_, _) =>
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
        using (var host = CreateConsumerHost((_, _) =>
        {
            firstAttempt.TrySetResult();
            throw new TimeoutException();
        }, maxAttempts: 10, initialDelay: "00:00:01", consumerLog: new ConsumerLog((level, exception) =>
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
            await PublishAsync(host, message);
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

    [Fact]
    public async Task InFlightFailureDuringShutdown_LeavesMessageForRedelivery()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var failAttempt = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var draining = Signal();
        var message = new TestMessage(Guid.NewGuid());
        using (var host = CreateConsumerHost((_, _) =>
        {
            started.TrySetResult();
            return failAttempt.Task.WaitAsync(TimeSpan.FromSeconds(30));
        }, maxAttempts: 1, consumerLog: Draining(draining)))
        {
            await host.StartAsync();
            await PublishAsync(host, message);
            await started.Task.WaitAsync(TimeSpan.FromSeconds(30));
            var stop = host.StopAsync();
            await draining.Task.WaitAsync(TimeSpan.FromSeconds(30));
            failAttempt.SetException(new TimeoutException());
            await stop;
        }

        var body = await ReceiveBodyAsync(Queue);
        body.ShouldBe(JsonSerializer.SerializeToUtf8Bytes(message));
        await using var connection = await broker.ConnectAsync();
        await using var channel = await connection.CreateChannelAsync();
        (await channel.MessageCountAsync(DeadLetterQueue)).ShouldBe(0u);
    }

    [Fact]
    public async Task TwoConsumersOnOneQueue_ShareTheMessagesAndHandleEachOnce()
    {
        // Each host holds the first message it gets until released. At prefetch 1 a held message keeps the broker from
        // giving that host another, so the second message must go to the other host.
        var handled = new ConcurrentQueue<(string Host, Guid Id)>();
        var aHolding = Signal();
        var bHolding = Signal();
        var release = Signal();
        var allSettled = Signal();
        var settled = 0;
        var messages = Enumerable.Range(0, 10).Select(_ => new TestMessage(Guid.NewGuid())).ToArray();
        ConsumerLog Settles() => new((_, _) => { }, onMessage: text =>
        {
            // Logged after the delivery's ack: the event that a delivery was settled.
            if (text == "Finished processing message." && Interlocked.Increment(ref settled) == messages.Length)
            {
                allSettled.TrySetResult();
            }
        });
        Func<IServiceProvider, TestMessage, Task> Holding(string host, TaskCompletionSource holding) => async (_, message) =>
        {
            handled.Enqueue((host, message.Id));
            if (holding.TrySetResult())
            {
                await release.Task.WaitAsync(TimeSpan.FromSeconds(30));
            }
        };

        using (var a = CreateConsumerHost(Holding("A", aHolding), consumerLog: Settles()))
        using (var b = CreateConsumerHost(Holding("B", bHolding), consumerLog: Settles()))
        {
            await a.StartAsync();
            await b.StartAsync();
            await PublishAsync(a, messages[0]);
            await PublishAsync(a, messages[1]);
            await Task.WhenAll(aHolding.Task, bHolding.Task).WaitAsync(TimeSpan.FromSeconds(30));
            (await PassiveDeclare(Queue)).ConsumerCount.ShouldBe(2u);

            release.SetResult();
            foreach (var message in messages[2..])
            {
                await PublishAsync(a, message);
            }

            await allSettled.Task.WaitAsync(TimeSpan.FromSeconds(30));
            await a.StopAsync();
            await b.StopAsync();
        }

        // Closing both channels returns any unacknowledged delivery to the queue as ready. An ack sent before the close is
        // processed first (one channel, in order), so no ready message proves every message was acknowledged.
        handled.Select(h => h.Id).ShouldBe(messages.Select(m => m.Id), ignoreOrder: true);
        handled.Select(h => h.Host).Distinct().Count().ShouldBe(2);
        (await PassiveDeclare(Queue)).MessageCount.ShouldBe(0u);
        (await PassiveDeclare(DeadLetterQueue)).MessageCount.ShouldBe(0u);
    }

    [Fact]
    public async Task StopWhileHandling_CancelsTheConsumerWaitsForTheHandlerAndAcks()
    {
        var m1 = new TestMessage(Guid.NewGuid());
        var m2 = new TestMessage(Guid.NewGuid());
        var handledByA = new ConcurrentQueue<Guid>();
        var handledByB = new ConcurrentQueue<Guid>();
        var aHolding = Signal();
        var release = Signal();
        var draining = Signal();
        var bFinished = Signal();

        using (var a = CreateConsumerHost(async (_, message) =>
        {
            handledByA.Enqueue(message.Id);
            aHolding.TrySetResult();
            await release.Task.WaitAsync(TimeSpan.FromSeconds(30));
        }, consumerLog: Draining(draining)))
        {
            await a.StartAsync();
            await PublishAsync(a, m1);
            await aHolding.Task.WaitAsync(TimeSpan.FromSeconds(30));
            // At prefetch 1 the held m1 keeps m2 ready on the queue.
            await PublishAsync(a, m2);

            var stop = a.StopAsync();
            // Logged after the broker confirmed the consumer's cancel. A quorum queue keeps counting a cancelled consumer
            // in its declare-ok while it holds an unacked delivery (m1), so the cancel is read from the consumer listing.
            await draining.Task.WaitAsync(TimeSpan.FromSeconds(30));
            (await broker.ListConsumerTagsAsync(Queue)).ShouldBeEmpty();
            (await PassiveDeclare(Queue)).MessageCount.ShouldBe(1u);
            stop.IsCompleted.ShouldBeFalse();

            release.SetResult();
            await stop;
        }

        // An unacknowledged m1 would be back on the queue next to m2.
        (await PassiveDeclare(Queue)).MessageCount.ShouldBe(1u);

        using (var b = CreateConsumerHost((_, message) =>
        {
            handledByB.Enqueue(message.Id);
            return Task.CompletedTask;
        }, consumerLog: new ConsumerLog((_, _) => { }, onMessage: text =>
        {
            if (text == "Finished processing message.")
            {
                bFinished.TrySetResult();
            }
        })))
        {
            await b.StartAsync();
            await bFinished.Task.WaitAsync(TimeSpan.FromSeconds(30));
            await b.StopAsync();
        }

        (await PassiveDeclare(Queue)).MessageCount.ShouldBe(0u);
        (await PassiveDeclare(DeadLetterQueue)).MessageCount.ShouldBe(0u);
        handledByA.ShouldBe([m1.Id]);
        handledByB.ShouldBe([m2.Id]);
    }

    [Fact]
    public async Task ConsumerStartedBeforeAnyPublisher_DeclaresExchange()
    {
        using var host = CreateConsumerHost();

        await host.StartAsync();

        await using var connection = await broker.ConnectAsync();
        await using var channel = await connection.CreateChannelAsync();
        await channel.ExchangeDeclarePassiveAsync(_exchange);
        await host.StopAsync();
    }

    [Fact]
    public async Task ReceivedMessage_CarriesMessageIdAndCorrelationIdInScopeAndSpan()
    {
        // A consumer host disposed earlier in the process must not silence the consumer spans of later hosts.
        using (var first = CreateConsumerHost())
        {
            await first.StartAsync();
            await first.StopAsync();
        }

        var identity = new MessageIdentity(Guid.NewGuid(), Guid.NewGuid());
        var span = new TaskCompletionSource<Activity>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == "NCafe.MessageBus.Consumer",
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
            ActivityStopped = activity =>
            {
                if (Equals(activity.GetTagItem("messaging.destination"), _exchange))
                {
                    span.TrySetResult(activity);
                }
            },
        };
        ActivitySource.AddActivityListener(listener);
        var scopes = new List<object>();
        var consumerLog = new ConsumerLog((_, _) => { }, state =>
        {
            lock (scopes)
            {
                scopes.Add(state);
            }
        });
        using var host = CreateConsumerHost(consumerLog: consumerLog);
        await host.StartAsync();

        await host.Services.GetRequiredService<RabbitMqPublisher>()
            .Publish(new TestMessage(Guid.NewGuid()), identity, TimeSpan.FromSeconds(30), CancellationToken.None);

        var activity = await span.Task.WaitAsync(TimeSpan.FromSeconds(30));
        activity.GetTagItem("messaging.message.id").ShouldBe(identity.MessageId.ToString());
        activity.GetTagItem("messaging.message.conversation_id").ShouldBe(identity.CorrelationId.ToString());
        lock (scopes)
        {
            scopes.OfType<IEnumerable<KeyValuePair<string, object>>>().ShouldContain(scope =>
                scope.Contains(new KeyValuePair<string, object>("MessageId", identity.MessageId.ToString())) &&
                scope.Contains(new KeyValuePair<string, object>("CorrelationId", identity.CorrelationId.ToString())));
        }

        await host.StopAsync();
    }

    [Theory]
    [InlineData(0, "00:00:00.010")]
    [InlineData(3, "00:00:02")]
    [InlineData(3, "50.00:00:00")]
    public async Task InvalidRetrySettings_StopMessageConsumerStartup(int maxAttempts, string initialDelay)
    {
        using var host = CreateConsumerHost(maxAttempts: maxAttempts, initialDelay: initialDelay);

        await Should.ThrowAsync<OptionsValidationException>(() => host.StartAsync());
    }

    private static Task PublishAsync(IHost host, TestMessage message)
        => host.Services.GetRequiredService<RabbitMqPublisher>()
            .Publish(message, new MessageIdentity(Guid.NewGuid(), message.Id), TimeSpan.FromSeconds(30), CancellationToken.None);

    private async Task<QueueDeclareOk> PassiveDeclare(string queue)
    {
        await using var connection = await broker.ConnectAsync();
        await using var channel = await connection.CreateChannelAsync();
        return await channel.QueueDeclarePassiveAsync(queue);
    }

    private static TaskCompletionSource Signal() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    // Completes when StopAsync starts waiting for one delivery in flight.
    private static ConsumerLog Draining(TaskCompletionSource draining) => new((_, _) => { }, onMessage: text =>
    {
        if (text.StartsWith("Stopping: waiting for 1 ", StringComparison.Ordinal))
        {
            draining.TrySetResult();
        }
    });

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
        Func<IServiceProvider, TestMessage, Task>? handler = null, bool includeQueuePrefix = true,
        int maxAttempts = 3, string initialDelay = "00:00:00.010", ConsumerLog? consumerLog = null)
    {
        var host = CreateHost(consume: true, queuePrefix: includeQueuePrefix ? _queuePrefix : null,
            maxAttempts: maxAttempts, initialDelay: initialDelay, consumerLog: consumerLog);
        host.Services.GetRequiredService<IMessageSubscriber>()
            .Subscribe<TestMessage>(handler ?? ((_, _) => Task.CompletedTask));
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
            builder.Services.AddScoped<AttemptScopeMarker>();
        }

        if (consumerLog is not null)
        {
            builder.Services.AddSingleton<ILogger<RabbitMqConsumerService>>(consumerLog);
        }

        return builder.Build();
    }

    private sealed class ConsumerLog(
        Action<LogLevel, Exception?> onLog, Action<object>? onScope = null, Action<string>? onMessage = null)
        : ILogger<RabbitMqConsumerService>
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull
        {
            onScope?.Invoke(state);
            return null;
        }

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            onLog(logLevel, exception);
            onMessage?.Invoke(formatter(state, exception));
        }
    }

    private sealed class AttemptScopeMarker;

    private sealed record TestMessage(Guid Id) : IBusMessage;
}

public sealed class RabbitMqBrokerFixture : IAsyncLifetime
{
    private readonly RabbitMqContainer _container = new RabbitMqBuilder("rabbitmq:4.4-management").Build();

    public string ConnectionString => _container.GetConnectionString();

    public Task<IConnection> ConnectAsync() => new ConnectionFactory { Uri = new Uri(ConnectionString) }.CreateConnectionAsync();

    // The broker's own consumer listing; unlike a queue's declare-ok count it leaves out cancelled consumers.
    public async Task<string[]> ListConsumerTagsAsync(string queue)
    {
        var result = await _container.ExecAsync(["rabbitmqctl", "list_consumers", "--quiet", "--no-table-headers", "queue_name", "consumer_tag"]);
        result.ExitCode.ShouldBe(0, result.Stderr);
        return [.. result.Stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(line => line.Split('\t'))
            .Where(columns => columns[0] == queue)
            .Select(columns => columns[1])];
    }

    public Task PauseAsync() => _container.PauseAsync();

    public Task UnpauseAsync() => _container.UnpauseAsync();

    public Task InitializeAsync() => _container.StartAsync();

    public Task DisposeAsync() => _container.DisposeAsync().AsTask();
}
