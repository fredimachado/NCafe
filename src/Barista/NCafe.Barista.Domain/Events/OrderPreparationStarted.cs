using NCafe.Core.Domain;

namespace NCafe.Barista.Domain.Events;

public sealed record OrderPreparationStarted : Event
{
    public OrderPreparationStarted(Guid id, int remake)
    {
        Id = id;
        Remake = remake;
        PreparationStartedAt = DateTimeOffset.UtcNow;
    }

    public int Remake { get; init; }
    public DateTimeOffset PreparationStartedAt { get; init; }
}
