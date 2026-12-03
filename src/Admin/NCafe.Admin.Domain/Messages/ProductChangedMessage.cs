using NCafe.Core.MessageBus;

namespace NCafe.Admin.Domain.Messages;

// The whole product after an edit. Version: the event's revision in the product's stream.
public sealed record ProductChangedMessage(Guid Id, string Name, string Description, decimal Price, long Version) : IBusMessage;
