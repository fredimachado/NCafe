using NCafe.Core.Exceptions;

namespace NCafe.Cashier.Domain.Exceptions;

public class CannotRefundOrderException(Guid orderId)
    : ConflictException($"Cannot refund order '{orderId}' unless it is canceled.")
{
    public Guid OrderId { get; } = orderId;
}
