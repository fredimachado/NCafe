using NCafe.Core.Domain;

namespace NCafe.Cashier.Domain.Events;

internal sealed record OrderHandedOver : Event
{
    public OrderHandedOver(Guid id, DateTimeOffset handedOverAt)
    {
        Id = id;
        HandedOverAt = handedOverAt;
    }

    public DateTimeOffset HandedOverAt { get; }
}
