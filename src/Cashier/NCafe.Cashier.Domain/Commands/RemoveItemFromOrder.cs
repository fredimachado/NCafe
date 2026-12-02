using MediatR;
using NCafe.Cashier.Domain.Entities;
using NCafe.Cashier.Domain.Exceptions;
using NCafe.Core.Repositories;
using System.Text.Json.Serialization;

namespace NCafe.Cashier.Domain.Commands;

// JsonRequired: a body without version is a 400, not a write at revision 0.
public record RemoveItemFromOrder(Guid OrderId, Guid ProductId, int Quantity, [property: JsonRequired] long Version)
    : IRequest<OrderVersion>;

internal sealed class RemoveItemFromOrderHandler(IRepository repository) : IRequestHandler<RemoveItemFromOrder, OrderVersion>
{
    private readonly IRepository _repository = repository;

    public async Task<OrderVersion> Handle(RemoveItemFromOrder command, CancellationToken cancellationToken)
    {
        var order = await _repository.GetById<Order>(command.OrderId, command.Version) ?? throw new OrderNotFoundException(command.OrderId);

        order.RemoveItem(command.ProductId, command.Quantity);

        return new OrderVersion(await _repository.Save(order));
    }
}
