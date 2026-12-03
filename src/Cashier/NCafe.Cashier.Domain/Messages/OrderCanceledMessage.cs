using NCafe.Core.MessageBus;

namespace NCafe.Cashier.Domain.Messages;

public sealed record OrderCanceledMessage(Guid Id, DateTimeOffset CanceledAt) : IBusMessage;
