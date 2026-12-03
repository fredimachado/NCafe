using MediatR;
using Microsoft.Extensions.Logging;
using NCafe.Barista.Domain.Entities;
using NCafe.Barista.Domain.Exceptions;
using NCafe.Barista.Domain.ValueObjects;
using NCafe.Core.Exceptions;
using NCafe.Core.Repositories;

namespace NCafe.Barista.Domain.Commands;

public record RemakeOrder(Guid OrderId, int Remake, DateTimeOffset RequestedAt) : IRequest<RemakeOrderResult>;

// Closed: only this assembly can derive from it, and both cases are sealed, so these two are all there is.
public closed record RemakeOrderResult
{
    // A redelivery or a superseded delivery can return a later state of the reopened ticket.
    public sealed record Reopened(Ticket Ticket) : RemakeOrderResult;

    public sealed record Ignored : RemakeOrderResult;
}

internal sealed class RemakeOrderHandler(IRepository repository, ILogger<RemakeOrderHandler> logger)
    : IRequestHandler<RemakeOrder, RemakeOrderResult>
{
    internal const int MaxAttempts = 3;

    public async Task<RemakeOrderResult> Handle(RemakeOrder command, CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            var order = await repository.GetLatest<BaristaOrder>(command.OrderId) ?? throw new OrderNotFoundException(command.OrderId);

            // In-memory aggregates can already have pending events when the command arrives.
            var pendingBefore = order.GetPendingEvents().Count;
            order.RequestRemake(command.Remake, command.RequestedAt);
            if (order.GetPendingEvents().Count > pendingBefore)
            {
                try
                {
                    await repository.Save(order);
                }
                catch (AggregateConflictException) when (attempt < MaxAttempts)
                {
                    logger.LogInformation(
                        "Order {OrderId} changed while recording remake {Remake}; reloading (attempt {Attempt} of {MaxAttempts}).",
                        command.OrderId, command.Remake, attempt, MaxAttempts);
                    continue;
                }
            }

            return order.IsOpen
                ? new RemakeOrderResult.Reopened(order.ToTicket(order.Version))
                : new RemakeOrderResult.Ignored();
        }
    }
}
