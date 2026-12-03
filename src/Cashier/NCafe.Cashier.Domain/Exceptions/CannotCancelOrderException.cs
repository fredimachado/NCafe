using NCafe.Core.Exceptions;

namespace NCafe.Cashier.Domain.Exceptions;

public class CannotCancelOrderException(Guid orderId)
    : ConflictException($"Cannot cancel order '{orderId}' after it was handed over.")
{
    public Guid OrderId { get; } = orderId;
}
