using System.Diagnostics;
using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using KurrentDB.Client;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NCafe.Core.Domain;
using NCafe.Core.MessageBus;
using NCafe.Infrastructure.EventStore;
using NCafe.Infrastructure.MessageBrokers.RabbitMQ;
using NCafe.Infrastructure.Tests.Fixtures;
using NCafe.Infrastructure.Tests.MessageBrokers;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using RabbitMQ.Client.Exceptions;
using Shouldly;

namespace NCafe.Infrastructure.Tests.EventStore;

public sealed class EventStoreOutboxRelayTests(KurrentDbFixture eventStore, RabbitMqBrokerFixture broker)
    : IClassFixture<KurrentDbFixture>, IClassFixture<RabbitMqBrokerFixture>, IAsyncLifetime
{
    private const string RoutingKey = "relayed_message";
    private static readonly TimeSpan Guard = TimeSpan.FromSeconds(30);
    private readonly string _category = $"relay{Guid.NewGuid():N}";
    private readonly string _group = $"group-{Guid.NewGuid():N}";
    private readonly string _exchange = $"exchange-{Guid.NewGuid():N}";
    private readonly List<IHost> _hosts = [];
    private TestQueue? _queue;

    private string Stream => $"$ce-{_category}";

    [Fact]
    public async Task UnroutablePublish_LeavesEventUnacked_UntilAQueueIsBound()
    {
        var log = new RelayLog();
        await StartRelayAsync(log);

        var appended = await AppendAsync(new ToPublish { Id = Guid.NewGuid() });
        await log.WaitForAsync(e => e.Level == LogLevel.Warning && e.Exception is PublishReturnException);
        var queue = await BindQueueAsync();

        var received = await queue.WaitForAsync(appended.EventId.ToGuid());
        received.MessageId.ShouldBe(appended.EventId.ToGuid().ToString());
    }

    [Fact]
    public async Task NackedPublish_IsRetriedAfterTheQueueDrains()
    {
        await using var connection = await broker.ConnectAsync();
        // With confirms, the pre-fill publish below returns only once the broker has enqueued it, so the queue is full
        // before the relay publishes.
        await using var channel = await connection.CreateChannelAsync(
            new CreateChannelOptions(publisherConfirmationsEnabled: true, publisherConfirmationTrackingEnabled: true));
        // Classic: a quorum queue with the same arguments accepted two publishes before nacking.
        var full = await channel.QueueDeclareAsync("", durable: false, exclusive: true, autoDelete: true,
            arguments: new Dictionary<string, object?>
            {
                ["x-queue-type"] = "classic",
                ["x-max-length"] = 1,
                ["x-overflow"] = "reject-publish",
            });
        await RabbitMqTopology.DeclareExchangeAsync(channel, _exchange, CancellationToken.None);
        await channel.QueueBindAsync(full.QueueName, _exchange, RoutingKey);
        await channel.BasicPublishAsync("", full.QueueName, mandatory: true, new BasicProperties(), new byte[] { 1 });
        var log = new RelayLog();
        await StartRelayAsync(log);

        var appended = await AppendAsync(new ToPublish { Id = Guid.NewGuid() });
        await log.WaitForAsync(e => e.Level == LogLevel.Warning && e.Exception is PublishException { IsReturn: false });
        await channel.QueuePurgeAsync(full.QueueName);

        var received = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var consumer = new AsyncEventingBasicConsumer(channel);
        consumer.ReceivedAsync += (_, delivery) =>
        {
            received.TrySetResult(delivery.BasicProperties.MessageId);
            return Task.CompletedTask;
        };
        await channel.BasicConsumeAsync(full.QueueName, autoAck: true, consumer);
        (await received.Task.WaitAsync(Guard)).ShouldBe(appended.EventId.ToGuid().ToString());
    }

    [Fact]
    public async Task RelayedMessage_CarriesEventIdAndAggregateId()
    {
        var queue = await BindQueueAsync();
        await StartRelayAsync();
        var aggregateId = Guid.NewGuid();

        var appended = await AppendAsync(new ToPublish { Id = aggregateId });

        var received = await queue.WaitForAsync(appended.EventId.ToGuid());
        received.MessageId.ShouldBe(appended.EventId.ToGuid().ToString());
        received.CorrelationId.ShouldBe(aggregateId.ToString());
    }

    [Fact]
    public async Task TwoRelays_PublishEachEventOnce()
    {
        var queue = await BindQueueAsync();
        var logs = new[] { new RelayLog(), new RelayLog() };
        var first = await StartRelayAsync(logs[0]);
        var second = await StartRelayAsync(logs[1]);
        await WaitForGroupAsync(info => info.Connections.Count() == 2);

        var appended = new List<Guid>();
        for (var i = 0; i < 11; i++)
        {
            appended.Add((await AppendAsync(new ToPublish { Id = Guid.NewGuid() })).EventId.ToGuid());
        }

        await queue.WaitForAllAsync(appended);
        // The relay logs "Relayed" after Ack returns. An event received but not yet acked would go to the other
        // relay on stop and be published twice, so wait for every ack before stopping.
        await WaitUntilAsync(() => logs.SelectMany(log => log.Relayed()).Order().SequenceEqual(appended.Order()));
        // Ack returns once it is written to the request stream; wait until the server has applied every ack.
        await WaitForGroupAsync(info => info.Stats.TotalInFlightMessages == 0 && info.Stats.OutstandingMessagesCount == 0);
        await first.StopAsync();
        await second.StopAsync();
        await queue.DrainAsync();

        var relayed = queue.Received.Select(r => Guid.Parse(r.MessageId!)).ToList();
        relayed.Count.ShouldBe(11);
        relayed.ShouldBe(appended, ignoreOrder: true);
        (await queue.MessageCountAsync()).ShouldBe(0u);
    }

    [Fact]
    public async Task StopWhileWaitingToRetry_HandsEventToNextInstance()
    {
        var log = new RelayLog();
        var first = await StartRelayAsync(log, initialRetryDelay: "00:00:10", maxRetryDelay: "00:00:10");
        var appended = await AppendAsync(new ToPublish { Id = Guid.NewGuid() });
        await log.WaitForAsync(e => e.Level == LogLevel.Warning && e.Exception is PublishReturnException);

        // Stopping does not wait for the 10 s retry delay.
        await first.StopAsync().WaitAsync(TimeSpan.FromSeconds(5));
        var queue = await BindQueueAsync();
        await StartRelayAsync();

        await queue.WaitForAsync(appended.EventId.ToGuid());
    }

    [Fact]
    public async Task UnmappableEvent_IsParked_AndLaterEventsFlow()
    {
        var queue = await BindQueueAsync();
        var log = new RelayLog();
        await StartRelayAsync(log);

        await AppendAsync(new EventData(Uuid.NewUuid(), "Unparseable", Encoding.UTF8.GetBytes("{}"),
            Encoding.UTF8.GetBytes("""{"EventClrTypeName":"NCafe.DoesNotExist, NCafe.DoesNotExist"}""")));
        await AppendAsync(new Unmappable { Id = Guid.NewGuid() });
        var appended = await AppendAsync(new ToPublish { Id = Guid.NewGuid() });

        await queue.WaitForAsync(appended.EventId.ToGuid());
        await WaitForParkedAsync(2);
        // Parked by the relay on the first delivery, not by the server after a retry loop.
        log.Entries.Count(e => e.Level == LogLevel.Error).ShouldBe(2);
    }

    [Fact]
    public async Task SkippedAndIgnoredEvents_AreAckedWithoutPublishing()
    {
        var queue = await BindQueueAsync();
        var log = new RelayLog();
        await StartRelayAsync(log);

        await AppendAsync(new ToSkip { Id = Guid.NewGuid() });
        await AppendAsync(new ToIgnore { Id = Guid.NewGuid() });
        var sentinel = await AppendAsync(new ToPublish { Id = Guid.NewGuid() });

        await queue.WaitForAsync(sentinel.EventId.ToGuid());
        await queue.DrainAsync();
        queue.Received.Select(r => r.MessageId).ShouldBe([sentinel.EventId.ToGuid().ToString()]);
        log.Entries.Count(e => e.Level == LogLevel.Information && Equals(e.Get("Reason"), "legacy")).ShouldBe(1);
    }

    [Fact]
    public async Task DeletedGroup_IsRecreated()
    {
        var queue = await BindQueueAsync();
        var log = new RelayLog();
        await StartRelayAsync(log);
        await log.WaitForAsync(e => e.Message.StartsWith("Outbox relay subscribed", StringComparison.Ordinal));

        await eventStore.Subscriptions.DeleteToStreamAsync(Stream, _group);
        var appended = await AppendAsync(new ToPublish { Id = Guid.NewGuid() });

        await queue.WaitForAsync(appended.EventId.ToGuid());
    }

    [Fact]
    public async Task Group_IsDispatchToSingleWithRetryLimits()
    {
        var queue = await BindQueueAsync();
        await StartRelayAsync(maxRetryCount: null);
        var appended = await AppendAsync(new ToPublish { Id = Guid.NewGuid() });
        await queue.WaitForAsync(appended.EventId.ToGuid());

        var settings = (await eventStore.Subscriptions.GetInfoToStreamAsync(Stream, _group)).Settings.ShouldNotBeNull();

        settings.ConsumerStrategyName.ShouldBe(SystemConsumerStrategies.DispatchToSingle);
        settings.ResolveLinkTos.ShouldBeTrue();
        settings.MaxRetryCount.ShouldBe(60);
        settings.MessageTimeout.ShouldBe(TimeSpan.FromSeconds(60));
    }

    [Fact]
    public async Task ExhaustedRetries_AreParkedWithAnError()
    {
        var log = new RelayLog();
        await StartRelayAsync(log, maxRetryCount: 2);
        var aggregateId = Guid.NewGuid();

        var appended = await AppendAsync(new ToPublish { Id = aggregateId });

        var error = await log.WaitForAsync(e => e.Level == LogLevel.Error);
        error.Get("EventType").ShouldBe(nameof(ToPublish));
        error.Get("EventId").ShouldBe(appended.EventId.ToGuid());
        error.Get("CorrelationId").ShouldBe(aggregateId);
        await WaitForParkedAsync(1);
        log.Retrying().ShouldBe([0, 1]);

        var queue = await BindQueueAsync();
        await eventStore.Subscriptions.ReplayParkedMessagesToStreamAsync(Stream, _group);
        await queue.WaitForAsync(appended.EventId.ToGuid());
    }

    [Fact]
    public async Task ExistingGroupWithDifferentRetryCount_UsesStoredLimit()
    {
        await eventStore.Subscriptions.CreateToStreamAsync(Stream, _group, new PersistentSubscriptionSettings(
            resolveLinkTos: true, startFrom: StreamPosition.Start, messageTimeout: TimeSpan.FromSeconds(60),
            maxRetryCount: 1, consumerStrategyName: SystemConsumerStrategies.DispatchToSingle));
        var log = new RelayLog();
        await StartRelayAsync(log, maxRetryCount: 5);

        await AppendAsync(new ToPublish { Id = Guid.NewGuid() });

        var mismatch = await log.WaitForAsync(e => e.Level == LogLevel.Warning && e.Get("Stored") is not null);
        mismatch.Get("Stored").ShouldBe(1);
        mismatch.Get("Configured").ShouldBe(5);
        await log.WaitForAsync(e => e.Level == LogLevel.Error);
        log.Retrying().ShouldBe([0]);
        await WaitForParkedAsync(1);
    }

    [Fact]
    public async Task RelayedMessage_ContinuesTheTraceOfTheAppend()
    {
        using var source = new ActivitySource("Test");
        using var listener = new ActivityListener
        {
            // KurrentDB.Client writes the trace into the event metadata only when its source is listened to.
            ShouldListenTo = s => s.Name is "Test" or "kurrentdb" or EventStoreOutboxRelay.ActivitySourceName,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
        };
        ActivitySource.AddActivityListener(listener);
        var queue = await BindQueueAsync();
        await StartRelayAsync();

        EventData appended;
        string traceId;
        using (var request = source.StartActivity("request").ShouldNotBeNull())
        {
            traceId = request.TraceId.ToHexString();
            appended = await AppendAsync(new ToPublish { Id = Guid.NewGuid() });
        }

        var received = await queue.WaitForAsync(appended.EventId.ToGuid());
        received.TraceParent.ShouldNotBeNull().Split('-')[1].ShouldBe(traceId);
    }

    [Fact]
    public async Task MalformedTraceMetadata_IsStillPublishedAndAcked()
    {
        var queue = await BindQueueAsync();
        await StartRelayAsync();
        var aggregateId = Guid.NewGuid();
        var eventId = Guid.NewGuid();
        // Over HTTP, so KurrentDB.Client cannot inject its own trace: the malformed values stay as written.
        var body = $$"""
            [{
              "eventId": "{{eventId}}",
              "eventType": "{{nameof(ToPublish)}}",
              "data": { "Id": "{{aggregateId}}" },
              "metadata": { "EventClrTypeName": "{{typeof(ToPublish).AssemblyQualifiedName}}", "$traceId": 42, "$spanId": true }
            }]
            """;
        using var http = new HttpClient { BaseAddress = eventStore.HttpBaseAddress };
        using var content = new StringContent(body, Encoding.UTF8);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/vnd.eventstore.events+json");
        (await http.PostAsync($"/streams/{_category}-{aggregateId:N}", content)).EnsureSuccessStatusCode();
        var second = await AppendAsync(new ToPublish { Id = Guid.NewGuid() });

        await queue.WaitForAllAsync([eventId, second.EventId.ToGuid()]);
        await queue.DrainAsync();
        queue.Received.Select(r => r.MessageId).ShouldBe([eventId.ToString(), second.EventId.ToGuid().ToString()], ignoreOrder: true);
        await WaitForParkedAsync(0);
    }

    [Fact]
    public async Task ExistingGroupWithShortMessageTimeout_IsNotConsumed()
    {
        await eventStore.Subscriptions.CreateToStreamAsync(Stream, _group, new PersistentSubscriptionSettings(
            resolveLinkTos: true, startFrom: StreamPosition.Start, messageTimeout: TimeSpan.FromSeconds(5),
            maxRetryCount: 60, consumerStrategyName: SystemConsumerStrategies.DispatchToSingle));
        var queue = await BindQueueAsync();
        var log = new RelayLog();
        await AppendAsync(new ToPublish { Id = Guid.NewGuid() });

        await StartRelayAsync(log);

        var error = await log.WaitForAsync(e => e.Level == LogLevel.Error);
        error.Get("Stored").ShouldBe(TimeSpan.FromSeconds(5));
        // PublishTimeout 10 s + the test's MaxRetryDelay 200 ms + SettlementMargin 20 s.
        error.Get("Required").ShouldBe(TimeSpan.FromSeconds(30.2));
        // A second Error means a whole backoff cycle passed without subscribing.
        await log.WaitForAsync(e => e.Level == LogLevel.Error && !ReferenceEquals(e, error));
        (await eventStore.Subscriptions.GetInfoToStreamAsync(Stream, _group)).Connections.ShouldBeEmpty();
        await queue.DrainAsync();
        queue.Received.ShouldBeEmpty();
    }

    [Fact]
    public async Task ExistingGroupWithResolveLinkTosFalse_IsNotConsumed()
    {
        await eventStore.Subscriptions.CreateToStreamAsync(Stream, _group, new PersistentSubscriptionSettings(
            resolveLinkTos: false, startFrom: StreamPosition.Start, messageTimeout: TimeSpan.FromSeconds(60),
            maxRetryCount: 60, consumerStrategyName: SystemConsumerStrategies.DispatchToSingle));
        var queue = await BindQueueAsync();
        var log = new RelayLog();
        var appended = await AppendAsync(new ToPublish { Id = Guid.NewGuid() });

        await StartRelayAsync(log);

        var error = await log.WaitForAsync(e => e.Level == LogLevel.Error);
        error.Get("Stored").ShouldBe(false);
        await log.WaitForAsync(e => e.Level == LogLevel.Error && !ReferenceEquals(e, error));
        (await eventStore.Subscriptions.GetInfoToStreamAsync(Stream, _group)).Connections.ShouldBeEmpty();
        await queue.DrainAsync();
        queue.Received.ShouldBeEmpty();

        await eventStore.Subscriptions.UpdateToStreamAsync(Stream, _group, new PersistentSubscriptionSettings(
            resolveLinkTos: true, startFrom: StreamPosition.Start, messageTimeout: TimeSpan.FromSeconds(60),
            maxRetryCount: 60, consumerStrategyName: SystemConsumerStrategies.DispatchToSingle));

        await queue.WaitForAsync(appended.EventId.ToGuid());
    }

    [Fact]
    public async Task SoftDeletedStream_ParksUnresolvedLink_AcksMetadata_AndLaterEventsFlow()
    {
        var queue = await BindQueueAsync();
        var log = new RelayLog();
        var deletedId = Guid.NewGuid();
        await AppendAsync(new ToPublish { Id = deletedId });
        // The category stream keeps its link to the event; resolving it now finds nothing. Soft-delete also links
        // a $metadata event into the category.
        await eventStore.Client.DeleteAsync($"{_category}-{deletedId:N}", StreamState.Any);

        await StartRelayAsync(log);
        var appended = await AppendAsync(new ToPublish { Id = Guid.NewGuid() });

        await queue.WaitForAsync(appended.EventId.ToGuid());
        await WaitForParkedAsync(1);
        log.Entries.Where(e => e.Level == LogLevel.Error).Select(e => e.Get("Target"))
            .ShouldContain($"0@{_category}-{deletedId:N}");
        log.Entries.ShouldNotContain(e => e.Level == LogLevel.Error && Equals(e.Get("EventType"), "$metadata"));
        await log.WaitForAsync(e => e.Level == LogLevel.Debug && Equals(e.Get("EventType"), "$metadata"));
        // No Warning: the relay never dropped its subscription over the link.
        log.Entries.ShouldNotContain(e => e.Level == LogLevel.Warning);
        await queue.DrainAsync();
        queue.Received.Select(r => r.MessageId).ShouldBe([appended.EventId.ToGuid().ToString()]);
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        foreach (var host in _hosts)
        {
            await host.StopAsync();
            host.Dispose();
        }

        if (_queue is not null)
        {
            await _queue.DisposeAsync();
        }
    }

    private async Task<IHost> StartRelayAsync(
        RelayLog? log = null, string initialRetryDelay = "00:00:00.050", string maxRetryDelay = "00:00:00.200",
        int? maxRetryCount = 60)
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Configuration.Sources.Clear();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:eventstore"] = eventStore.ConnectionString,
            ["ConnectionStrings:rabbitmq"] = broker.ConnectionString,
            ["RabbitMq:ExchangeName"] = _exchange,
            ["EventStore:EnableOutboxRelay"] = "true",
            ["EventStore:OutboxRelay:Stream"] = Stream,
            ["EventStore:OutboxRelay:GroupName"] = _group,
            ["EventStore:OutboxRelay:InitialRetryDelay"] = initialRetryDelay,
            ["EventStore:OutboxRelay:MaxRetryDelay"] = maxRetryDelay,
        });
        if (maxRetryCount is not null)
        {
            builder.Configuration["EventStore:OutboxRelay:MaxRetryCount"] = maxRetryCount.Value.ToString(CultureInfo.InvariantCulture);
        }

        builder.AddRabbitMQClient("rabbitmq");
        builder.AddEventStore("eventstore");
        builder.AddEventStoreOutboxRelay<TestMapper>("eventstore");
        if (log is not null)
        {
            builder.Services.AddSingleton<ILogger<EventStoreOutboxRelay>>(log);
        }

        var host = builder.Build();
        _hosts.Add(host);
        await host.StartAsync();
        return host;
    }

    private Task<EventData> AppendAsync(Event @event) => AppendAsync(@event.AsEventData(), @event.Id);

    private async Task<EventData> AppendAsync(EventData data, Guid? streamId = null)
    {
        await eventStore.Client.AppendToStreamAsync($"{_category}-{(streamId ?? Guid.NewGuid()):N}", StreamState.Any, [data]);
        return data;
    }

    private async Task<TestQueue> BindQueueAsync()
    {
        _queue = await TestQueue.CreateAsync(broker, _exchange, RoutingKey);
        return _queue;
    }

    // KurrentDB raises no event for these server-side states, so they are polled under the usual guard.
    private Task WaitForParkedAsync(int expected)
        => WaitForGroupAsync(info => info.Stats.ParkedMessageCount == expected);

    private async Task WaitForGroupAsync(Func<PersistentSubscriptionInfo, bool> condition)
    {
        using var guard = new CancellationTokenSource(Guard);
        while (true)
        {
            try
            {
                if (condition(await eventStore.Subscriptions.GetInfoToStreamAsync(Stream, _group, cancellationToken: guard.Token)))
                {
                    return;
                }
            }
            catch (PersistentSubscriptionNotFoundException)
            {
            }

            await Task.Delay(TimeSpan.FromMilliseconds(100), guard.Token);
        }
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        using var guard = new CancellationTokenSource(Guard);
        while (!condition())
        {
            await Task.Delay(TimeSpan.FromMilliseconds(100), guard.Token);
        }
    }

    public sealed record ToPublish : Event;

    public sealed record ToSkip : Event;

    public sealed record ToIgnore : Event;

    public sealed record Unmappable : Event;

    public sealed record RelayedMessage(Guid Id) : IBusMessage;

    public sealed class TestMapper : IOutboxMessageMapper
    {
        public OutboxMapping Map(Event @event) => @event switch
        {
            ToPublish e => new OutboxMapping.Publish(new RelayedMessage(e.Id)),
            ToSkip => new OutboxMapping.Skip("legacy"),
            ToIgnore => new OutboxMapping.Ignore(),
            _ => throw new InvalidOperationException($"{@event.GetType().Name} cannot be mapped."),
        };
    }

    private sealed record LogEntry(LogLevel Level, Exception? Exception, string Message, IReadOnlyDictionary<string, object?> State)
    {
        public object? Get(string key) => State.TryGetValue(key, out var value) ? value : null;
    }

    private sealed class RelayLog : ILogger<EventStoreOutboxRelay>
    {
        private readonly List<LogEntry> _entries = [];
        private readonly List<(Func<LogEntry, bool> Match, TaskCompletionSource<LogEntry> Found)> _waiters = [];

        public IReadOnlyList<LogEntry> Entries
        {
            get
            {
                lock (_entries)
                {
                    return [.. _entries];
                }
            }
        }

        public IEnumerable<Guid> Relayed() => Entries
            .Where(e => e.Level == LogLevel.Information && e.Message.StartsWith("Relayed", StringComparison.Ordinal))
            .Select(e => (Guid)e.Get("EventId")!);

        public IEnumerable<int> Retrying() => Entries
            .Where(e => e.Level == LogLevel.Warning && e.Get("RetryCount") is not null)
            .Select(e => (int)e.Get("RetryCount")!);

        public Task<LogEntry> WaitForAsync(Func<LogEntry, bool> match)
        {
            var found = new TaskCompletionSource<LogEntry>(TaskCreationOptions.RunContinuationsAsynchronously);
            lock (_entries)
            {
                var existing = _entries.FirstOrDefault(match);
                if (existing is not null)
                {
                    return Task.FromResult(existing);
                }

                _waiters.Add((match, found));
            }

            return found.Task.WaitAsync(Guard);
        }

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            var values = state as IEnumerable<KeyValuePair<string, object?>> ?? [];
            var entry = new LogEntry(logLevel, exception, formatter(state, exception),
                values.GroupBy(kv => kv.Key).ToDictionary(g => g.Key, g => g.First().Value));
            lock (_entries)
            {
                _entries.Add(entry);
                foreach (var waiter in _waiters.Where(w => w.Match(entry)).ToList())
                {
                    waiter.Found.TrySetResult(entry);
                    _waiters.Remove(waiter);
                }
            }
        }
    }

    private sealed record Delivery(string? MessageId, string? CorrelationId, string? TraceParent);

    private sealed class TestQueue : IAsyncDisposable
    {
        private readonly List<Delivery> _received = [];
        private readonly List<(Func<IReadOnlyList<Delivery>, bool> Done, TaskCompletionSource Found)> _waiters = [];
        private IConnection _connection = null!;
        private IChannel _channel = null!;
        private string _queue = null!;

        // Excludes the markers DrainAsync publishes.
        public IReadOnlyList<Delivery> Received
        {
            get
            {
                lock (_received)
                {
                    return [.. _received.Where(d => d.CorrelationId != MarkerCorrelation)];
                }
            }
        }

        private const string MarkerCorrelation = "drain-marker";

        public static async Task<TestQueue> CreateAsync(RabbitMqBrokerFixture broker, string exchange, string routingKey)
        {
            var queue = new TestQueue { _connection = await broker.ConnectAsync() };
            queue._channel = await queue._connection.CreateChannelAsync();
            queue._queue = (await queue._channel.QueueDeclareAsync("", durable: false, exclusive: true, autoDelete: true)).QueueName;
            await RabbitMqTopology.DeclareExchangeAsync(queue._channel, exchange, CancellationToken.None);
            await queue._channel.QueueBindAsync(queue._queue, exchange, routingKey);
            var consumer = new AsyncEventingBasicConsumer(queue._channel);
            consumer.ReceivedAsync += (_, delivery) =>
            {
                var traceParent = delivery.BasicProperties.Headers?.TryGetValue("traceparent", out var value) == true && value is byte[] bytes
                    ? Encoding.UTF8.GetString(bytes)
                    : null;
                queue.Add(new Delivery(delivery.BasicProperties.MessageId, delivery.BasicProperties.CorrelationId, traceParent));
                return Task.CompletedTask;
            };
            await queue._channel.BasicConsumeAsync(queue._queue, autoAck: true, consumer);
            return queue;
        }

        public async Task<Delivery> WaitForAsync(Guid messageId)
        {
            await WaitUntilAsync(received => received.Any(d => d.MessageId == messageId.ToString()));
            return Received.First(d => d.MessageId == messageId.ToString());
        }

        public Task WaitForAllAsync(IEnumerable<Guid> messageIds)
        {
            var expected = messageIds.Select(id => id.ToString()).ToHashSet();
            return WaitUntilAsync(received => expected.IsSubsetOf(received.Select(d => d.MessageId ?? "")));
        }

        // The queue is FIFO with one consumer: once the marker arrives, everything enqueued before it has arrived.
        public async Task DrainAsync()
        {
            var marker = Guid.NewGuid().ToString();
            await _channel.BasicPublishAsync("", _queue, mandatory: true,
                new BasicProperties { MessageId = marker, CorrelationId = MarkerCorrelation }, Array.Empty<byte>());
            await WaitUntilAsync(_ => { lock (_received) { return _received.Any(d => d.MessageId == marker); } });
        }

        public Task<uint> MessageCountAsync() => _channel.MessageCountAsync(_queue);

        public async ValueTask DisposeAsync()
        {
            await _channel.DisposeAsync();
            await _connection.DisposeAsync();
        }

        private Task WaitUntilAsync(Func<IReadOnlyList<Delivery>, bool> done)
        {
            var found = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            lock (_received)
            {
                if (done(Received))
                {
                    return Task.CompletedTask;
                }

                _waiters.Add((done, found));
            }

            return found.Task.WaitAsync(Guard);
        }

        private void Add(Delivery delivery)
        {
            lock (_received)
            {
                _received.Add(delivery);
                foreach (var waiter in _waiters.Where(w => w.Done(Received)).ToList())
                {
                    waiter.Found.TrySetResult();
                    _waiters.Remove(waiter);
                }
            }
        }
    }
}
