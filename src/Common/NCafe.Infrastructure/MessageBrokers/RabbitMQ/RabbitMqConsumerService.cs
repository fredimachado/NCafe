using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NCafe.Core.MessageBus;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using RabbitMQ.Client.Exceptions;
using System.Collections.Concurrent;
using System.Diagnostics;

namespace NCafe.Infrastructure.MessageBrokers.RabbitMQ;
internal class RabbitMqConsumerService(
    IServiceProvider serviceProvider,
    IConnection connection,
    IMessageSubscriber messageSubscriber,
    IOptions<RabbitMqSettings> options,
    ILogger<RabbitMqConsumerService> logger) : IHostedService, IDisposable
{
    // A subscription's channel and consumer tag. The entry stays in _consumers until its channel is closed or an abort has
    // been issued, so whichever path ends it (normal stop, deadline, failed stop step, Dispose) owns it exactly once.
    // Nested types are internal: InfrastructureTests requires BeInternal() of nested types too.
    internal sealed class ConsumerChannel(IChannel channel)
    {
        public IChannel Channel { get; } = channel;

        // Null until consuming and after the broker cancel; NCafe.Infrastructure has no nullable context.
        public string ConsumerTag { get; set; }
    }

    private readonly ConcurrentDictionary<string, ConsumerChannel> _consumers = new();
    private readonly CancellationTokenSource _stopping = new();
    // Deliveries inside the callback. Incremented first thing, so a delivery is either awaited by StopAsync or sees the
    // stop at its next attempt and leaves.
    private int _inFlight;
    private readonly TaskCompletionSource _drained = new(TaskCreationOptions.RunContinuationsAsynchronously);
    // The first StopAsync's task; a later call shares it instead of starting another stop.
    private readonly Lock _stopGate = new();
    private Task _stop;
    private readonly IServiceProvider _serviceProvider = serviceProvider;
    private readonly IConnection _connection = connection;
    private readonly IMessageSubscriber _messageSubscriber = messageSubscriber;
    private readonly RabbitMqSettings _settings = options.Value;
    private readonly ILogger _logger = logger;

    // Static and never disposed: it lives as long as the process and is shared by every consumer host in it.
    private readonly static ActivitySource ConsumerActivitySource = new("NCafe.MessageBus.Consumer");

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        foreach (var handler in _messageSubscriber.Handlers)
        {
            await Subscribe(handler.Key, handler.Value, cancellationToken);
        }
    }

    private async Task Subscribe(Type type, Func<IServiceProvider, object, Task> handler, CancellationToken cancellationToken)
    {
        var exchange = RabbitMqWireFormat.SubscribeExchange(type, _settings.ExchangeName);
        var routingKey = RabbitMqWireFormat.RoutingKey(type);
        var queue = $"{_settings.QueuePrefix}.{exchange}.{routingKey}";
        var deadLetterQueue = $"{queue}.dead-letter";

        var channelKey = GetChannelKey(exchange, queue, routingKey);
        if (_consumers.ContainsKey(channelKey))
        {
            return;
        }

        var channel = await _connection.CreateChannelAsync(cancellationToken: cancellationToken);
        var entry = new ConsumerChannel(channel);
        if (!_consumers.TryAdd(channelKey, entry))
        {
            _logger.LogError("Error while adding RabbitMQ channel for exchange '{Exchange}', queue '{Queue}', routingKey '{RoutingKey}'.",
                exchange, queue, routingKey);
            channel.Dispose();
            return;
        }

        _logger.LogInformation("Added the channel: {ChannelNumber} for exchange '{Exchange}', queue '{Queue}', routingKey '{RoutingKey}'.",
            channel.ChannelNumber, exchange, queue, routingKey);

        await channel.QueueDeclareAsync(deadLetterQueue, durable: true, exclusive: false, autoDelete: false,
            arguments: new Dictionary<string, object> { ["x-queue-type"] = "quorum" },
            cancellationToken: cancellationToken);
        await channel.QueueDeclareAsync(queue, durable: true, exclusive: false, autoDelete: false,
            arguments: MainQueueArguments(deadLetterQueue), cancellationToken: cancellationToken);

        await RabbitMqTopology.DeclareExchangeAsync(channel, exchange, cancellationToken);
        await channel.QueueBindAsync(queue, exchange, routingKey, cancellationToken: cancellationToken);
        await channel.BasicQosAsync(prefetchSize: 0, prefetchCount: 1, global: false, cancellationToken);

        var consumer = new AsyncEventingBasicConsumer(channel);
        consumer.ReceivedAsync += async (_, args) =>
        {
            Interlocked.Increment(ref _inFlight);
            try
            {
                await HandleDelivery(channel, type, handler, args);
            }
            finally
            {
                Interlocked.Decrement(ref _inFlight);
                // The count is read again after the stop flag: the value this decrement returned can be stale by then, when
                // a delivery on another channel was admitted before the stop began and is still running.
                if (_stopping.IsCancellationRequested && Volatile.Read(ref _inFlight) == 0)
                {
                    _drained.TrySetResult();
                }
            }
        };

        entry.ConsumerTag = await channel.BasicConsumeAsync(queue, autoAck: false, consumer, cancellationToken);

        _logger.LogInformation("Subscribed to {MessageType} with routing key {RoutingKey} on exchange {Exchange}.",
            type.Name, routingKey, exchange);
    }

    private async Task HandleDelivery(
        IChannel channel, Type type, Func<IServiceProvider, object, Task> handler, BasicDeliverEventArgs args)
    {
        // Start an activity with a name following the semantic convention of the OpenTelemetry messaging specification.
        // https://github.com/open-telemetry/semantic-conventions/blob/main/docs/messaging/messaging-spans.md#span-name
        using var activity = ConsumerActivitySource.StartActivity($"{args.RoutingKey} receive", ActivityKind.Consumer);

        var messageId = args.BasicProperties.MessageId;
        var correlationId = args.BasicProperties.CorrelationId;
        using var logScope = _logger.BeginScope(new Dictionary<string, object>
        {
            ["MessageId"] = messageId,
            ["CorrelationId"] = correlationId,
        });
        activity?.SetTag("messaging.message.id", messageId);
        activity?.SetTag("messaging.message.conversation_id", correlationId);

        object message;
        try
        {
            message = RabbitMqWireFormat.Deserialize(args.Body.Span, type);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Dead-lettering message {MessageId} because the body could not be deserialized as {MessageType}.",
                messageId, type.Name);
            await channel.BasicNackAsync(args.DeliveryTag, multiple: false, requeue: false);
            return;
        }

        _logger.LogInformation("Received {MessageType} Message: {@Message}", type.Name, message);
        RabbitMqHelper.AddMessagingTags(activity, message, ExchangeType.Topic, args.Exchange, args.RoutingKey);

        var maxAttempts = _settings.Retry.MaxAttempts;
        for (var attempt = 1; ; attempt++)
        {
            // Checked before every attempt, retries included: after stop began no attempt is admitted, so the
            // delivery goes back to the broker instead of starting work StopAsync would have to wait for.
            _logger.LogDebug("Starting attempt {Attempt} of {MaxAttempts} for message {MessageId}.",
                attempt, maxAttempts, messageId);
            if (_stopping.IsCancellationRequested)
            {
                _logger.LogDebug("Leaving message {MessageId} unacknowledged during shutdown.", messageId);
                return;
            }

            try
            {
                using var scope = _serviceProvider.CreateScope();
                await handler(scope.ServiceProvider, message);
                break;
            }
            catch (Exception ex)
            {
                if (_stopping.IsCancellationRequested)
                {
                    _logger.LogDebug(ex, "Leaving message {MessageId} unacknowledged during shutdown.", messageId);
                    return;
                }

                if (attempt >= maxAttempts || MessageFailureClassifier.Classify(ex) == MessageFailure.Permanent)
                {
                    _logger.LogError(ex, "Dead-lettering message {MessageId} after {Attempt} attempt(s).", messageId, attempt);
                    await channel.BasicNackAsync(args.DeliveryTag, multiple: false, requeue: false);
                    return;
                }

                var delay = _settings.Retry.DelayBefore(attempt + 1);
                _logger.LogWarning(ex, "Attempt {Attempt} of {MaxAttempts} failed for message {MessageId}. Retrying in {Delay}.",
                    attempt, maxAttempts, messageId, delay);

                try
                {
                    await Task.Delay(delay, _stopping.Token);
                }
                catch (OperationCanceledException exOnStop) when (_stopping.IsCancellationRequested)
                {
                    _logger.LogDebug(exOnStop, "Leaving message {MessageId} unacknowledged during shutdown.", messageId);
                    return;
                }
            }
        }

        await channel.BasicAckAsync(args.DeliveryTag, multiple: false);
        _logger.LogInformation("Finished processing message.");
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        lock (_stopGate)
        {
            return _stop ??= Stop(cancellationToken);
        }
    }

    // Cancels the consumers at the broker, waits for the deliveries in flight, then closes the channels. Every broker wait
    // is bounded by the token; once it is cancelled while something is still pending, the channels still owned are aborted
    // and the stop returns.
    private async Task Stop(CancellationToken cancellationToken)
    {
        await _stopping.CancelAsync();
        // ConsumerTag is cleared by the broker cancel; the close step still names the consumer in its Warning.
        var consumerTags = _consumers.ToDictionary(c => c.Key, c => c.Value.ConsumerTag);
        try
        {
            foreach (var (key, entry) in _consumers)
            {
                if (entry.ConsumerTag is { } tag
                    && await StopStep(key, entry, tag, ct => entry.Channel.BasicCancelAsync(tag, noWait: false, ct), cancellationToken))
                {
                    entry.ConsumerTag = null;
                }
            }

            if (Volatile.Read(ref _inFlight) == 0)
            {
                _drained.TrySetResult();
            }
            else
            {
                _logger.LogInformation("Stopping: waiting for {InFlight} message(s) in flight.", Volatile.Read(ref _inFlight));
            }

            await _drained.Task.WaitAsync(cancellationToken);

            foreach (var (key, entry) in _consumers)
            {
                // Closed, or found already closed: only now does the entry leave _consumers.
                var consumerTag = consumerTags.GetValueOrDefault(key);
                if (await StopStep(key, entry, consumerTag, ct => entry.Channel.CloseAsync(ct), cancellationToken)
                    && _consumers.TryRemove(key, out _))
                {
                    DisposeChannel(entry.Channel, consumerTag);
                }
            }
        }
        catch (Exception ex) when (cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning(ex, "Stop deadline reached with {InFlight} message(s) in flight; the broker redelivers them.",
                Volatile.Read(ref _inFlight));
            foreach (var (key, entry) in _consumers)
            {
                if (_consumers.TryRemove(key, out _))
                {
                    _ = AbortThenDispose(entry.Channel, consumerTags.GetValueOrDefault(key));
                }
            }
        }
    }

    // Runs one broker call of the stop on one channel. True when it completed or found the channel already closed. A
    // failure that is not the stop token's cancellation (the client's own RPC timeout, for one) gives the channel up: it
    // is aborted and disposed, and the stop goes on with the next channel. Anything while the token is cancelled
    // propagates to the deadline path.
    private async Task<bool> StopStep(
        string key, ConsumerChannel entry, string consumerTag, Func<CancellationToken, Task> operation,
        CancellationToken cancellationToken)
    {
        try
        {
            await Bounded(operation, cancellationToken);
            return true;
        }
        catch (Exception ex) when (ex is AlreadyClosedException or OperationInterruptedException or IOException)
        {
            _logger.LogDebug(ex, "The channel of consumer {ConsumerTag} was already closed.", consumerTag);
            return true;
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning(ex, "Stopping consumer {ConsumerTag} failed; aborting its channel.", consumerTag);
            if (_consumers.TryRemove(key, out _))
            {
                _ = AbortThenDispose(entry.Channel, consumerTag);
            }

            return false;
        }
    }

    // The client may not honour the token for the whole handshake, so the wait is bounded here. A call left behind has its
    // fault observed, so it never surfaces as an unobserved task exception.
    private async Task Bounded(Func<CancellationToken, Task> operation, CancellationToken cancellationToken)
    {
        var pending = operation(cancellationToken);
        try
        {
            await pending.WaitAsync(cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            _ = pending.ContinueWith(t => _logger.LogDebug(t.Exception, "A broker call abandoned at stop failed."),
                CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
            throw;
        }
    }

    // Runs synchronously up to the abort's first incomplete await, so the abort is issued before StopAsync returns, which
    // never waits for it: the client's abort waits for a running handler. The channel is disposed only once it completed.
    private async Task AbortThenDispose(IChannel channel, string consumerTag)
    {
        try
        {
            await channel.AbortAsync();
        }
        catch (Exception ex)
        {
            // AbortAsync is documented not to throw; this only keeps the abandoned task from faulting unobserved.
            _logger.LogDebug(ex, "Aborting a channel at stop failed.");
        }

        DisposeChannel(channel, consumerTag);
    }

    // The client's Dispose rethrows a server-initiated close that failed. Such a failure must not end the stop before the
    // other channels, nor fault an abandoned abort task unobserved.
    private void DisposeChannel(IChannel channel, string consumerTag)
    {
        try
        {
            channel.Dispose();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Disposing the channel of consumer {ConsumerTag} failed.", consumerTag);
        }
    }

    public void Dispose()
    {
        // The connection belongs to the container and is shared; only our channels are ours.
        // A stop takes the entries it closes or aborts, so what is left here was never reached by one.
        foreach (var key in _consumers.Keys)
        {
            if (_consumers.TryRemove(key, out var entry))
            {
                DisposeChannel(entry.Channel, entry.ConsumerTag);
            }
        }
    }

    // At-least-once dead-lettering keeps a message in this queue until the dead-letter queue confirms it. RabbitMQ only
    // honours that strategy with the reject-publish overflow; with the default drop-head it falls back to at-most-once,
    // even without a length limit. No length limit is set: the only publishers are the outbox relays, and a full queue
    // would nack them until their KurrentDB retry window runs out and the events are parked.
    private static Dictionary<string, object> MainQueueArguments(string deadLetterQueue) => new()
    {
        ["x-queue-type"] = "quorum",
        ["x-dead-letter-exchange"] = "",
        ["x-dead-letter-routing-key"] = deadLetterQueue,
        ["x-dead-letter-strategy"] = "at-least-once",
        ["x-overflow"] = "reject-publish",
    };

    private static string GetChannelKey(string exchange, string queue, string routingKey)
        => $"{exchange}:{queue}:{routingKey}";
}
