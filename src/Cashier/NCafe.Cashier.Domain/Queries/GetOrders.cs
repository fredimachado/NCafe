using MediatR;
using NCafe.Cashier.Domain.ReadModels;
using NCafe.Core.ReadModels;

namespace NCafe.Cashier.Domain.Queries;

public record GetOrders : IRequest<Order[]>
{
    public const int Limit = 20;
}

internal sealed class GetOrdersHandler(IReadModelRepository<Order> orders) : IRequestHandler<GetOrders, Order[]>
{
    // The newest orders, plus every order that still owes a refund whatever its age: the screen retries a refund from
    // the order's row.
    public async Task<Order[]> Handle(GetOrders query, CancellationToken cancellationToken)
    {
        var newestFirst = (await orders.GetAll()).OrderByDescending(order => order.PlacedAt).ToArray();
        return [.. newestFirst.Where((order, index) => index < GetOrders.Limit || order.OwesRefund())];
    }
}
