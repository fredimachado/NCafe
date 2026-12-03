using NCafe.Core.Exceptions;

namespace NCafe.Cashier.Domain.Exceptions;

public class CannotRemakeOrderException(Guid orderId)
    : ConflictException($"Cannot remake order '{orderId}' before it is prepared or after it is canceled.")
{
    public Guid OrderId { get; } = orderId;
}
