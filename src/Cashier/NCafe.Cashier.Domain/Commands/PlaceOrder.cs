using MediatR;
using NCafe.Cashier.Domain.Entities;
using NCafe.Cashier.Domain.Exceptions;
using NCafe.Cashier.Domain.ValueObjects;
using NCafe.Core.Repositories;
using System.Text.Json.Serialization;

namespace NCafe.Cashier.Domain.Commands;

// The order's revision after placing, which the payment sends back, and the total it will charge.
public sealed record PlacedOrder(long Version, decimal Total);

// JsonRequired: a body without version is a 400, not a write at revision 0.
public record PlaceOrder(Guid OrderId, Customer Customer, [property: JsonRequired] long Version) : IRequest<PlacedOrder>;

internal sealed class PlaceOrderHandler(
    IRepository repository,
    TimeProvider timeProvider) : IRequestHandler<PlaceOrder, PlacedOrder>
{
    private readonly IRepository _repository = repository;
    private readonly TimeProvider _timeProvider = timeProvider;

    public async Task<PlacedOrder> Handle(PlaceOrder command, CancellationToken cancellationToken)
    {
        var order = await _repository.GetById<Order>(command.OrderId, command.Version) ?? throw new OrderNotFoundException(command.OrderId);

        order.PlaceOrder(command.Customer, _timeProvider.GetUtcNow());

        return new PlacedOrder(await _repository.Save(order), order.Total);
    }
}
