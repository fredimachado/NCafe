using Ardalis.GuardClauses;
using MediatR;
using Microsoft.Extensions.Logging;
using NCafe.Cashier.Domain.Entities;
using NCafe.Cashier.Domain.Exceptions;
using NCafe.Core.Exceptions;
using NCafe.Core.Repositories;

namespace NCafe.Cashier.Domain.Commands;

public record RecordOrderPreparing(Guid OrderId, DateTimeOffset StartedAt, int Remake) : IRequest;

public record RecordOrderCompleted(Guid OrderId, DateTimeOffset CompletedAt, int Remake) : IRequest;

internal sealed class RecordOrderPreparingHandler(IRepository repository, ILogger<RecordOrderPreparingHandler> logger)
    : IRequestHandler<RecordOrderPreparing>
{
    public Task Handle(RecordOrderPreparing command, CancellationToken cancellationToken) =>
        OrderProgress.Record(repository, logger, command.OrderId, order => order.StartPreparation(command.StartedAt, command.Remake));
}

internal sealed class RecordOrderCompletedHandler(IRepository repository, ILogger<RecordOrderCompletedHandler> logger)
    : IRequestHandler<RecordOrderCompleted>
{
    public Task Handle(RecordOrderCompleted command, CancellationToken cancellationToken) =>
        OrderProgress.Record(repository, logger, command.OrderId, order => order.Complete(command.CompletedAt, command.Remake));
}

internal static class OrderProgress
{
    // A conflict here is almost always Barista's other progress message for the same order. Reloading and recomputing
    // settles it in this delivery, without spending the consumer's transport retries (RabbitMq:Retry).
    internal const int MaxAttempts = 3;

    // Barista's message is outside data: ArgumentException and domain exceptions dead-letter it (MessageFailure).
    // It carries no version a screen saw, so the latest revision is loaded. Save's append-time check turns a
    // concurrent append into AggregateConflictException; the change is then recomputed on a fresh load.
    public static async Task Record(IRepository repository, ILogger logger, Guid orderId, Action<Order> progress)
    {
        Guard.Against.Default(orderId);

        for (var attempt = 1; ; attempt++)
        {
            var order = await repository.GetLatest<Order>(orderId) ?? throw new OrderNotFoundException(orderId);

            // Compared with the count before this call, not with zero: an aggregate built in memory keeps every event
            // it raised pending, and only Infrastructure can clear them (AggregateRoot.ClearPendingEvents is internal).
            var pendingBefore = order.GetPendingEvents().Count;
            progress(order);
            if (order.GetPendingEvents().Count == pendingBefore)
            {
                logger.LogInformation(
                    "Order {OrderId} is already {Status} at remake {Remake}; the message changes nothing.", orderId, order.Status, order.Remake);
                return;
            }

            try
            {
                await repository.Save(order);
                return;
            }
            catch (AggregateConflictException) when (attempt < MaxAttempts)
            {
                logger.LogInformation(
                    "Order {OrderId} changed while recording Barista's progress; reloading (attempt {Attempt} of {MaxAttempts}).",
                    orderId, attempt, MaxAttempts);
            }
        }
    }
}
