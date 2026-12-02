using MediatR;
using NCafe.Barista.Domain.Entities;
using NCafe.Barista.Domain.Exceptions;
using NCafe.Core.Repositories;
using System.Text.Json.Serialization;

namespace NCafe.Barista.Domain.Commands;

// JsonRequired: a body without version is a 400, not a complete at revision 0.
public record CompleteOrder(Guid OrderId, [property: JsonRequired] long Version) : IRequest;

internal sealed class CompleteOrderHandler(IRepository repository) : IRequestHandler<CompleteOrder>
{
    private readonly IRepository _repository = repository;

    public async Task Handle(CompleteOrder command, CancellationToken cancellationToken)
    {
        var order = await _repository.GetById<BaristaOrder>(command.OrderId, command.Version) ?? throw new OrderNotFoundException(command.OrderId);

        order.CompletePreparation();

        await _repository.Save(order);
    }
}
