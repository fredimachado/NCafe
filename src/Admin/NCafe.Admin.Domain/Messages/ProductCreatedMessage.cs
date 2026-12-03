using NCafe.Core.MessageBus;

namespace NCafe.Admin.Domain.Messages;

public sealed record ProductCreatedMessage(Guid Id, string Name, decimal Price) : IBusMessage;
