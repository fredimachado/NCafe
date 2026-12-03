using MediatR;
using NCafe.Barista.Domain.Entities;
using NCafe.Barista.Domain.Exceptions;
using NCafe.Core.Repositories;
using System.Text.Json.Serialization;

namespace NCafe.Barista.Domain.Commands;

// The order's stream revision after the start, which the screen sends back to complete it.
public sealed record OrderVersion(long Version);

// JsonRequired: a body without version is a 400, not a start at revision 0.
public record StartOrder(Guid OrderId, [property: JsonRequired] long Version) : IRequest<OrderVersion>;

internal sealed class StartOrderHandler(IRepository repository) : IRequestHandler<StartOrder, OrderVersion>
{
    private readonly IRepository _repository = repository;

    public async Task<OrderVersion> Handle(StartOrder command, CancellationToken cancellationToken)
    {
        var order = await _repository.GetById<BaristaOrder>(command.OrderId, command.Version) ?? throw new OrderNotFoundException(command.OrderId);

        // Compared with the count before the call: an aggregate built in memory keeps its raised events pending.
        var pendingBefore = order.GetPendingEvents().Count;
        order.StartPreparation();

        // Already started at the version the screen saw: nothing to append, and that version is still current.
        return order.GetPendingEvents().Count == pendingBefore
            ? new OrderVersion(command.Version)
            : new OrderVersion(await _repository.Save(order));
    }
}
