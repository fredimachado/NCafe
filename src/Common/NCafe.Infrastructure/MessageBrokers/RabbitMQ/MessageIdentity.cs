namespace NCafe.Infrastructure.MessageBrokers.RabbitMQ;

internal sealed record MessageIdentity(Guid MessageId, Guid CorrelationId);
