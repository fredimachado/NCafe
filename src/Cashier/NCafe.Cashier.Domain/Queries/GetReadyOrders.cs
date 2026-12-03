using MediatR;
using NCafe.Cashier.Domain.ReadModels;
using NCafe.Core.ReadModels;

namespace NCafe.Cashier.Domain.Queries;

public record GetReadyOrders : IRequest<Order[]>;

internal sealed class GetReadyOrdersHandler(IReadModelRepository<Order> orders) : IRequestHandler<GetReadyOrders, Order[]>
{
    public async Task<Order[]> Handle(GetReadyOrders query, CancellationToken cancellationToken) =>
        [.. (await orders.GetAll())
            .Where(order => order.Status == OrderStatus.Completed)
            .OrderBy(order => order.CompletedAt)
            .ThenBy(order => order.PlacedAt)];
}
