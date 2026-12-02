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

    public async Task Publish<T>(T message) where T : class, IBusMessage
    {
        var routingKey = JsonNamingPolicy.SnakeCaseLower.ConvertName(typeof(T).Name);
        var exchange = ExchangeNameProvider.Get(_settings.ExchangeName);

        await using var channel = await _connection.CreateChannelAsync();

        RabbitMqHelper.AddMessagingTags(Activity.Current, message, ExchangeType.Topic, exchange, routingKey);

        var body = JsonSerializer.SerializeToUtf8Bytes(message);

        var basicProperties = new BasicProperties
        {
            MessageId = Guid.NewGuid().ToString("N"),
            CorrelationId = Guid.NewGuid().ToString("N"),
            Timestamp = new AmqpTimestamp(DateTimeOffset.UtcNow.ToUnixTimeSeconds()),
            Persistent = true,
        };

        await channel.BasicPublishAsync(exchange,
                                        routingKey,
                                        mandatory: false,
                                        basicProperties,
                                        body);

        _logger.LogInformation("Published {MessageType} message with routing key {RoutingKey} to Exchange {Exchange}. Message: {@Message}",
            message.GetType().Name, routingKey, exchange, message);
    }
}
