using MediatR;
using Microsoft.Extensions.Logging;
using NCafe.Barista.Domain.Entities;
using NCafe.Barista.Domain.Exceptions;
using NCafe.Core.Exceptions;
using NCafe.Core.Repositories;

namespace NCafe.Barista.Domain.Commands;

public record RemakeOrder(Guid OrderId, int Remake, DateTimeOffset RequestedAt) : IRequest<RemakeOrderResult>;

// Closed: only this assembly can derive from it, and both cases are sealed, so these two are all there is.
public closed record RemakeOrderResult
{
    // The reopened ticket at the remake's stream revision, which screens send back to start or complete it.
    public sealed record Reopened(
        long Version,
        int Remake,
        string Customer,
        IReadOnlyCollection<ValueObjects.OrderItem> Items,
        DateTimeOffset OrderPlacedAt) : RemakeOrderResult;

    // Canceled (the write-off stands), a later remake already recorded, or the reopened ticket already started or completed.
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

            // Also on a redelivery: an untouched reopened ticket is announced again, so a hub send that failed after the
            // save is retried. OrderPlacedAt has a value: only a placed order is reopened, since a stream started by a
            // cancel before the placement is canceled.
            return order.IsReopenedFor(command.Remake)
                ? new RemakeOrderResult.Reopened(order.RemakeVersion, order.Remake, order.Customer, order.Items, order.OrderPlacedAt.Value)
                : new RemakeOrderResult.Ignored();
        }
    }
}
