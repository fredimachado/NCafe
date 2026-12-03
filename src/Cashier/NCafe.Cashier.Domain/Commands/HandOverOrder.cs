using MediatR;
using NCafe.Cashier.Domain.Entities;
using NCafe.Cashier.Domain.Exceptions;
using NCafe.Core.Repositories;
using System.Text.Json.Serialization;

namespace NCafe.Cashier.Domain.Commands;

public record HandOverOrder(Guid OrderId, [property: JsonRequired] long Version) : IRequest;

internal sealed class HandOverOrderHandler(IRepository repository, TimeProvider timeProvider) : IRequestHandler<HandOverOrder>
{
    public async Task Handle(HandOverOrder command, CancellationToken cancellationToken)
    {
        var order = await repository.GetById<Order>(command.OrderId, command.Version)
            ?? throw new OrderNotFoundException(command.OrderId);

        var pendingBefore = order.GetPendingEvents().Count;
        order.HandOver(timeProvider.GetUtcNow());
        if (order.GetPendingEvents().Count > pendingBefore)
        {
            await repository.Save(order);
        }
    }
}
