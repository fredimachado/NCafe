using NCafe.Core.Domain;

namespace NCafe.Cashier.Domain.Events;

internal sealed record OrderCompleted : Event
{
    public OrderCompleted(Guid id, DateTimeOffset completedAt)
    {
        Id = id;
        CompletedAt = completedAt;
    }

    public DateTimeOffset CompletedAt { get; }
}
