using NCafe.Core.MessageBus;

namespace NCafe.Admin.Domain.Messages;

// Version: the delete's revision, a product's last (Admin refuses anything after a delete).
public sealed record ProductDeletedMessage(Guid Id, long Version) : IBusMessage;
