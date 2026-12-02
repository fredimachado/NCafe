using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NCafe.Core.MessageBus;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reflection;
using System.Text.Json;

namespace NCafe.Infrastructure.MessageBrokers.RabbitMQ;
internal class RabbitMqConsumerService(
    IServiceProvider serviceProvider,
    IConnection connection,
    IMessageSubscriber messageSubscriber,
    IOptions<RabbitMqSettings> options,
    ILogger<RabbitMqConsumerService> logger) : IHostedService, IDisposable
{
    private readonly ConcurrentDictionary<string, IChannel> _channels = new();
    private readonly CancellationTokenSource _stopping = new();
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
        var exchange = GeAttribute(type)?.ExchangeName ?? ExchangeNameProvider.Get(_settings.ExchangeName);
        var routingKey = JsonNamingPolicy.SnakeCaseLower.ConvertName(type.Name);
        var queue = $"{_settings.QueuePrefix}.{exchange}.{routingKey}";
        var deadLetterQueue = $"{queue}.dead-letter";

        var channelKey = GetChannelKey(exchange, queue, routingKey);
        if (_channels.ContainsKey(channelKey))
        {
            return;
        }

        var channel = await _connection.CreateChannelAsync(cancellationToken: cancellationToken);
        if (!_channels.TryAdd(channelKey, channel))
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
                message = JsonSerializer.Deserialize(args.Body.Span, type)
                    ?? throw new JsonException($"Message body for {type.Name} is null.");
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
        };

        await channel.BasicConsumeAsync(queue, autoAck: false, consumer, cancellationToken);

        _logger.LogInformation("Subscribed to {MessageType} with routing key {RoutingKey} on exchange {Exchange}.",
            type.Name, routingKey, exchange);
    }

    public Task StopAsync(CancellationToken cancellationToken) => _stopping.CancelAsync();

    public void Dispose()
    {
        foreach (var (key, channel) in _channels)
        {
            channel?.Dispose();
            _channels.TryRemove(key, out _);
        }

        try
        {
            _connection?.Dispose();
        }
        catch
        {
        }
    }

    private static MessageAttribute GeAttribute(MemberInfo type)
        => type.GetCustomAttribute<MessageAttribute>();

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
