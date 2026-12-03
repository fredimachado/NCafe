using NCafe.Core.Domain;

namespace NCafe.Cashier.Domain.Events;

internal sealed record OrderCanceled : Event
{
    public OrderCanceled(Guid id, DateTimeOffset canceledAt)
    {
        Id = id;
        CanceledAt = canceledAt;
    }

    public DateTimeOffset CanceledAt { get; }
}
