using RabbitMQ.Client;

namespace NCafe.Infrastructure.MessageBrokers.RabbitMQ;

internal static class RabbitMqTopology
{
    // Publisher and consumers both declare, so either side can start first on a fresh broker.
    public static Task DeclareExchangeAsync(IChannel channel, string exchange, CancellationToken cancellationToken)
        => channel.ExchangeDeclareAsync(exchange, ExchangeType.Topic, durable: true, autoDelete: false,
                                        cancellationToken: cancellationToken);
}
