using MediatR;
using NCafe.Barista.Domain.Entities;
using NCafe.Barista.Domain.Exceptions;
using NCafe.Core.Repositories;
using System.Text.Json.Serialization;

namespace NCafe.Barista.Domain.Commands;

public sealed record CompleteOrderResult(long Version, bool Appended);

// JsonRequired: a body without version is a 400, not a complete at revision 0.
public record CompleteOrder(Guid OrderId, [property: JsonRequired] long Version) : IRequest<CompleteOrderResult>;

internal sealed class CompleteOrderHandler(IRepository repository) : IRequestHandler<CompleteOrder, CompleteOrderResult>
{
    private readonly IRepository _repository = repository;

    public async Task<CompleteOrderResult> Handle(CompleteOrder command, CancellationToken cancellationToken)
    {
        var order = await _repository.GetById<BaristaOrder>(command.OrderId, command.Version) ?? throw new OrderNotFoundException(command.OrderId);

        var pendingBefore = order.GetPendingEvents().Count;
        order.CompletePreparation();
        return order.GetPendingEvents().Count == pendingBefore
            ? new CompleteOrderResult(command.Version, Appended: false)
            : new CompleteOrderResult(await _repository.Save(order), Appended: true);
    }
}
