using NCafe.Core.MessageBus;

namespace NCafe.Cashier.Domain.Messages;

// Cashier's own copy of Barista's contract (contracts/pacts/Cashier-Barista.json).
[Message("barista")]
public sealed record OrderPreparedMessage(Guid Id, DateTimeOffset PreparedAt) : IBusMessage;
