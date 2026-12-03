using MediatR;
using NCafe.Cashier.Domain.Commands;
using NCafe.Cashier.Domain.Messages;

namespace NCafe.Cashier.Api.Messaging;

public sealed class BaristaMessagesSubscriber(IMediator mediator)
{
    public Task Handle(OrderPreparedMessage message) =>
        mediator.Send(new RecordOrderCompleted(message.Id, message.PreparedAt));
}
