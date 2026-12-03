using NCafe.Core.MessageBus;

namespace NCafe.Cashier.Domain.Messages;

public sealed record OrderRemakeRequestedMessage(Guid Id, int Remake, DateTimeOffset RequestedAt) : IBusMessage;
