using NCafe.Core.Exceptions;

namespace NCafe.Cashier.Domain.Exceptions;

public class CannotPrepareOrderException(Guid orderId)
    : ConflictException($"Cannot record preparation of order '{orderId}' when it has not been placed.")
{
    public Guid OrderId { get; } = orderId;
}
