using NCafe.Core.MessageBus;

namespace NCafe.Admin.Domain.Messages;

// Version: the event's revision in the product's stream, by which Cashier orders a product's messages.
public sealed record ProductCreatedMessage(Guid Id, string Name, string Description, decimal Price, long Version) : IBusMessage;
