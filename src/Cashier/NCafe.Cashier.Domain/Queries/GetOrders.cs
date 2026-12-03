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
    public async Task<Order[]> Handle(GetOrders query, CancellationToken cancellationToken) =>
        [.. (await orders.GetAll()).OrderByDescending(order => order.PlacedAt).Take(GetOrders.Limit)];
}
