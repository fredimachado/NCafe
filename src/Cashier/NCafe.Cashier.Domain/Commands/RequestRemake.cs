using MediatR;
using NCafe.Cashier.Domain.Entities;
using NCafe.Cashier.Domain.Exceptions;
using NCafe.Core.Repositories;
using System.Text.Json.Serialization;

namespace NCafe.Cashier.Domain.Commands;

public sealed record RemakeOutcome(long Version, int Remake);

// JsonRequired: a body without version is a 400, not a write at revision 0.
public record RequestRemake(Guid OrderId, [property: JsonRequired] long Version) : IRequest<RemakeOutcome>;

internal sealed class RequestRemakeHandler(IRepository repository, TimeProvider timeProvider)
    : IRequestHandler<RequestRemake, RemakeOutcome>
{
    public async Task<RemakeOutcome> Handle(RequestRemake command, CancellationToken cancellationToken)
    {
        var order = await repository.GetById<Order>(command.OrderId, command.Version)
            ?? throw new OrderNotFoundException(command.OrderId);

        order.RequestRemake(timeProvider.GetUtcNow());

        return new RemakeOutcome(await repository.Save(order), order.Remake);
    }
}
