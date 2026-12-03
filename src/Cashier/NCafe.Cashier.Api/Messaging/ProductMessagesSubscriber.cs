using MediatR;
using NCafe.Cashier.Domain.Commands;
using NCafe.Cashier.Domain.Messages;

namespace NCafe.Cashier.Api.Messaging;

public sealed class ProductMessagesSubscriber(IMediator mediator)
{
    public Task Handle(ProductCreatedMessage message) =>
        mediator.Send(new AddProductToCatalog(message.Id, message.Name, message.Price));

    public Task Handle(ProductDeletedMessage message) =>
        mediator.Send(new RemoveProductFromCatalog(message.Id));
}
