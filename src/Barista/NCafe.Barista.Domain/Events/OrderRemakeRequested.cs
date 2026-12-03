using NCafe.Core.Domain;

namespace NCafe.Barista.Domain.Events;

public sealed record OrderRemakeRequested : Event
{
    public OrderRemakeRequested(Guid id, int remake, DateTimeOffset requestedAt)
    {
        Id = id;
        Remake = remake;
        RequestedAt = requestedAt;
    }

    public int Remake { get; init; }
    public DateTimeOffset RequestedAt { get; init; }
}
