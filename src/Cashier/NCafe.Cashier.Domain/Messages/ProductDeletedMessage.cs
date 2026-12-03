using NCafe.Core.MessageBus;

namespace NCafe.Cashier.Domain.Messages;

// Cashier's own copy of Admin's contract (contracts/pacts/Cashier-Admin.json).
[Message("admin")]
public sealed record ProductDeletedMessage(Guid Id) : IBusMessage;
