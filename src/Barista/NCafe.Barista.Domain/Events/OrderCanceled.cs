using NCafe.Core.Domain;

namespace NCafe.Barista.Domain.Events;

public sealed record OrderCanceled : Event
{
    public OrderCanceled(Guid id, DateTimeOffset canceledAt)
    {
        Id = id;
        CanceledAt = canceledAt;
    }

    public DateTimeOffset CanceledAt { get; init; }
}
