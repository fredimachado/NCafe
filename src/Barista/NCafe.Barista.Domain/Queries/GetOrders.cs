using MediatR;
using NCafe.Barista.Domain.ReadModels;
using NCafe.Core.ReadModels;

namespace NCafe.Barista.Domain.Queries;

public record GetOrders : IRequest<BaristaOrder[]>;

internal sealed class GetOrdersHandler(IReadModelRepository<BaristaOrder> orderRepository)
    : IRequestHandler<GetOrders, BaristaOrder[]>
{
    private readonly IReadModelRepository<BaristaOrder> _orderRepository = orderRepository;

    public async Task<BaristaOrder[]> Handle(GetOrders query, CancellationToken cancellationToken)
    {
        return (await _orderRepository.GetAll())
            .Where(order => !order.IsCompleted && !order.IsCanceled)
            .OrderBy(order => order.OrderPlacedAt)
            .ToArray();
    }
}
