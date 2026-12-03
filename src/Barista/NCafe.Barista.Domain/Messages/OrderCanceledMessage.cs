using NCafe.Core.MessageBus;

namespace NCafe.Barista.Domain.Messages;

[Message("cashier")]
public sealed record OrderCanceledMessage(Guid Id, DateTimeOffset CanceledAt) : IBusMessage;
