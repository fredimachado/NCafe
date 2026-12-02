using MediatR;
using NCafe.Cashier.Domain.Entities;
using NCafe.Cashier.Domain.Exceptions;
using NCafe.Cashier.Domain.ValueObjects;
using NCafe.Core.Repositories;

namespace NCafe.Cashier.Domain.Commands;

public record PlaceOrder(Guid OrderId, Customer Customer) : IRequest;

internal sealed class PlaceOrderHandler(
    IRepository repository,
    TimeProvider timeProvider) : IRequestHandler<PlaceOrder>
{
    private readonly IRepository _repository = repository;
    private readonly TimeProvider _timeProvider = timeProvider;

    public async Task Handle(PlaceOrder command, CancellationToken cancellationToken)
    {
        var order = await _repository.GetById<Order>(command.OrderId) ?? throw new OrderNotFoundException(command.OrderId);

        order.PlaceOrder(command.Customer, _timeProvider.GetUtcNow());

        await _repository.Save(order);
    }
}
