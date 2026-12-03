using Ardalis.GuardClauses;
using MediatR;
using Microsoft.Extensions.Logging;
using NCafe.Barista.Domain.Entities;
using NCafe.Core.Exceptions;
using NCafe.Core.Repositories;

namespace NCafe.Barista.Domain.Commands;

public record CancelOrder(Guid OrderId, DateTimeOffset CanceledAt) : IRequest<CancelOrderResult>;

public enum CancelOrderResult
{
    Canceled,
    AlreadyCanceled,
    CanceledBeforePlaced
}

internal sealed class CancelOrderHandler(IRepository repository, ILogger<CancelOrderHandler> logger)
    : IRequestHandler<CancelOrder, CancelOrderResult>
{
    internal const int MaxAttempts = 3;

    public async Task<CancelOrderResult> Handle(CancelOrder command, CancellationToken cancellationToken)
    {
        Guard.Against.Default(command.OrderId);
        Guard.Against.Default(command.CanceledAt);

        for (var attempt = 1; ; attempt++)
        {
            var order = await repository.GetLatest<BaristaOrder>(command.OrderId);
            var result = CancelOrderResult.CanceledBeforePlaced;
            if (order is null)
            {
                order = BaristaOrder.CanceledBeforePlaced(command.OrderId, command.CanceledAt);
            }
            else
            {
                // In-memory aggregates can already have pending events when the command arrives.
                var pendingBefore = order.GetPendingEvents().Count;
                order.Cancel(command.CanceledAt);
                if (order.GetPendingEvents().Count == pendingBefore)
                {
                    return order.OrderPlacedAt is null ? CancelOrderResult.CanceledBeforePlaced : CancelOrderResult.AlreadyCanceled;
                }

                result = CancelOrderResult.Canceled;
            }

            try
            {
                await repository.Save(order);
                return result;
            }
            catch (AggregateConflictException) when (attempt < MaxAttempts)
            {
                logger.LogInformation(
                    "Order {OrderId} changed while recording its cancel; reloading (attempt {Attempt} of {MaxAttempts}).",
                    command.OrderId, attempt, MaxAttempts);
            }
        }
    }
}
