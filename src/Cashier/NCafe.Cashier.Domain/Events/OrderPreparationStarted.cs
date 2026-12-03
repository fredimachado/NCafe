using NCafe.Core.Domain;

namespace NCafe.Cashier.Domain.Events;

internal sealed record OrderPreparationStarted : Event
{
    public OrderPreparationStarted(Guid id, DateTimeOffset startedAt)
    {
        Id = id;
        StartedAt = startedAt;
    }

    public DateTimeOffset StartedAt { get; }
}
