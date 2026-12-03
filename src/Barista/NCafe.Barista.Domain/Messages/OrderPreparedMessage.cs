using NCafe.Core.MessageBus;

namespace NCafe.Barista.Domain.Messages;

// Published to RabbitMq:ExchangeName ("barista"); Cashier keeps its own copy (contracts/pacts/Cashier-Barista.json).
public sealed record OrderPreparedMessage(Guid Id, DateTimeOffset PreparedAt, int Remake) : IBusMessage;
