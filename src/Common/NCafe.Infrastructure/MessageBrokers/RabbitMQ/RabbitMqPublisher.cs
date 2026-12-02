using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NCafe.Core.MessageBus;
using RabbitMQ.Client;
using System.Diagnostics;
using System.Text.Json;

namespace NCafe.Infrastructure.MessageBrokers.RabbitMQ;

internal class RabbitMqPublisher(IConnection connection, IOptions<RabbitMqSettings> options, ILogger<RabbitMqPublisher> logger) : IBusPublisher
{
    private readonly IConnection _connection = connection;
    private readonly RabbitMqSettings _settings = options.Value;
    private readonly ILogger _logger = logger;

    // Returns only after the broker confirmed the message, and always within `timeout`, channel cleanup included.
    // Throws PublishException (IsReturn=true for unroutable, false for a broker nack), AlreadyClosedException or
    // OperationInterruptedException when the channel or connection fails, TimeoutException when the attempt
    // outlives `timeout` (whichever part of the attempt noticed the deadline first), or OperationCanceledException
    // only when the caller's `cancellationToken` fired. Any exception means "not confirmed".
    public async Task Publish(IBusMessage message, MessageIdentity identity, TimeSpan timeout, CancellationToken cancellationToken)
    {
        // The only timer: the attempt and the wait below observe the same deadline, so a missed deadline is
        // always reported as a TimeoutException, whichever of them notices it first.
        var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(timeout);
        var attempt = PublishOnNewChannel(message, identity, deadline.Token);
        // Dispose the source only when the attempt has ended; an abandoned attempt still holds its token.
        _ = attempt.ContinueWith(task =>
        {
            deadline.Dispose();
            if (task.IsFaulted)
            {
                _logger.LogDebug(task.Exception, "Publish attempt for message {MessageId} ended with an error.", identity.MessageId);
            }
        }, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);

        try
        {
            // RabbitMQ.Client ignores the token in CreateChannelAsync and channel disposal (up to its 20 s continuation
            // timeout), so the wait, not the token, bounds the attempt. An abandoned attempt may still publish later;
            // the same MessageId makes that a harmless duplicate.
            await attempt.WaitAsync(deadline.Token);
        }
        catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException($"Message {identity.MessageId} was not confirmed within {timeout}.", ex);
        }
    }

    // Temporary until IBusPublisher is deleted: today's behaviour (random ids).
    Task IBusPublisher.Publish<T>(T message)
        => Publish(message, new MessageIdentity(Guid.NewGuid(), Guid.NewGuid()), TimeSpan.FromSeconds(10), CancellationToken.None);

    private async Task PublishOnNewChannel(IBusMessage message, MessageIdentity identity, CancellationToken cancellationToken)
    {
        // The runtime type, not the static one: serializing through IBusMessage gives "{}".
        var messageType = message.GetType();
        var routingKey = JsonNamingPolicy.SnakeCaseLower.ConvertName(messageType.Name);
        var exchange = ExchangeNameProvider.Get(_settings.ExchangeName);

        await using var channel = await _connection.CreateChannelAsync(
            new CreateChannelOptions(publisherConfirmationsEnabled: true, publisherConfirmationTrackingEnabled: true),
            cancellationToken);
        await RabbitMqTopology.DeclareExchangeAsync(channel, exchange, cancellationToken);

        RabbitMqHelper.AddMessagingTags(Activity.Current, message, ExchangeType.Topic, exchange, routingKey);

        var body = JsonSerializer.SerializeToUtf8Bytes(message, messageType);

        var basicProperties = new BasicProperties
        {
            MessageId = identity.MessageId.ToString(),
            CorrelationId = identity.CorrelationId.ToString(),
            Timestamp = new AmqpTimestamp(DateTimeOffset.UtcNow.ToUnixTimeSeconds()),
            Persistent = true,
        };

        // With publisher confirmation tracking, this returns only after the broker confirms, and throws when the
        // message is returned as unroutable (mandatory) or nacked.
        await channel.BasicPublishAsync(exchange,
                                        routingKey,
                                        mandatory: true,
                                        basicProperties,
                                        body,
                                        cancellationToken);

        _logger.LogInformation("Published {MessageType} message {MessageId} (correlation {CorrelationId}) with routing key {RoutingKey} to Exchange {Exchange}. Message: {@Message}",
            messageType.Name, identity.MessageId, identity.CorrelationId, routingKey, exchange, message);
    }
}
