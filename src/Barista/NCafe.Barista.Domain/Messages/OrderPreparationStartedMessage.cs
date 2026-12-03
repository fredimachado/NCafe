using NCafe.Core.MessageBus;

namespace NCafe.Barista.Domain.Messages;

// Published to RabbitMq:ExchangeName ("barista"); Cashier keeps its own copy (contracts/pacts/Cashier-Barista.json).
public sealed record OrderPreparationStartedMessage(Guid Id, DateTimeOffset StartedAt, int Remake) : IBusMessage;
