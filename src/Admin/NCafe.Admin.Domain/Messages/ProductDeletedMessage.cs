using NCafe.Core.MessageBus;

namespace NCafe.Admin.Domain.Messages;

public sealed record ProductDeletedMessage(Guid Id) : IBusMessage;
