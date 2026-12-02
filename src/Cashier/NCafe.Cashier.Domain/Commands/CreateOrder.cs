using MediatR;
using NCafe.Cashier.Domain.Entities;
using NCafe.Core.Repositories;

namespace NCafe.Cashier.Domain.Commands;

// Version is the new order's stream revision, which the next write sends back.
public sealed record CreatedOrder(Guid Id, long Version);

public record CreateOrder(string CreatedBy) : IRequest<CreatedOrder>;

internal sealed class CreateOrderHandler(
    IRepository repository,
    TimeProvider timeProvider) : IRequestHandler<CreateOrder, CreatedOrder>
{
    private readonly IRepository _repository = repository;
    private readonly TimeProvider _timeProvider = timeProvider;

    public async Task<CreatedOrder> Handle(CreateOrder command, CancellationToken cancellationToken)
    {
        var orderId = Guid.NewGuid();
        var order = new Order(orderId, command.CreatedBy, _timeProvider.GetUtcNow());

        return new CreatedOrder(orderId, await _repository.Save(order));
    }
}
