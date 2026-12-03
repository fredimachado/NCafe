using NCafe.Core.Exceptions;

namespace NCafe.Cashier.Domain.Exceptions;

public class CannotPayOrderException(Guid orderId)
    : ConflictException($"Cannot take payment for order '{orderId}' when it is not placed.")
{
    public Guid OrderId { get; } = orderId;
}
