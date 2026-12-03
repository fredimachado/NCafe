using NCafe.Core.Domain;

namespace NCafe.Cashier.Domain.Events;

internal sealed record OrderRemakeRequested : Event
{
    public OrderRemakeRequested(Guid id, int remake, DateTimeOffset requestedAt)
    {
        Id = id;
        Remake = remake;
        RequestedAt = requestedAt;
    }

    public int Remake { get; }
    public DateTimeOffset RequestedAt { get; }
}
