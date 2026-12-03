using NCafe.Core.Domain;

namespace NCafe.Barista.Domain.Events;

public sealed record OrderPreparationStarted : Event
{
    public OrderPreparationStarted(Guid id)
    {
        Id = id;
        PreparationStartedAt = DateTimeOffset.UtcNow;
    }

    public DateTimeOffset PreparationStartedAt { get; init; }
}
