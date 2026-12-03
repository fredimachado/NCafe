using MediatR;
using NCafe.Cashier.Domain.ReadModels;
using NCafe.Core.ReadModels;

namespace NCafe.Cashier.Domain.Queries;

public record GetReadyOrders : IRequest<Order[]>;

internal sealed class GetReadyOrdersHandler(IReadModelRepository<Order> orders) : IRequestHandler<GetReadyOrders, Order[]>
{
    public async Task<Order[]> Handle(GetReadyOrders query, CancellationToken cancellationToken) =>
        [.. (await orders.GetAll())
            .Where(order => order.Status == OrderStatus.Completed && order.Payment == PaymentStatus.Paid)
            .OrderBy(ReadyAt)
            .ThenBy(order => order.PlacedAt)];

    private static DateTimeOffset? ReadyAt(Order order) =>
        order.PaidAt is { } paidAt && paidAt > order.CompletedAt ? paidAt : order.CompletedAt;
}
