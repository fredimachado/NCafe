using NCafe.Core.Domain;

namespace NCafe.Barista.Domain.Events;

public sealed record OrderPrepared : Event
{
    public OrderPrepared(Guid id, int remake)
    {
        Id = id;
        Remake = remake;
        OrderPreparedAt = DateTimeOffset.UtcNow;
    }

    public int Remake { get; init; }
    public DateTimeOffset OrderPreparedAt { get; init; }
}
