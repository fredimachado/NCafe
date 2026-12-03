using NCafe.Core.Domain;

namespace NCafe.Cashier.Domain.Events;

internal sealed record OrderAbandoned : Event
{
    public OrderAbandoned(Guid id, DateTimeOffset abandonedAt)
    {
        Id = id;
        AbandonedAt = abandonedAt;
    }

    public DateTimeOffset AbandonedAt { get; }
}
