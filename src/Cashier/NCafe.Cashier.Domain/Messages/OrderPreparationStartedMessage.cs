using NCafe.Core.MessageBus;

namespace NCafe.Cashier.Domain.Messages;

// Cashier's own copy of Barista's contract (contracts/pacts/Cashier-Barista.json).
[Message("barista")]
public sealed record OrderPreparationStartedMessage(Guid Id, DateTimeOffset StartedAt) : IBusMessage;
