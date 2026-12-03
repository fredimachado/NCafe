using NCafe.Core.Exceptions;

namespace NCafe.Cashier.Domain.Exceptions;

public class CannotHandOverUnpaidOrderException(Guid orderId)
    : ConflictException($"Cannot hand over order '{orderId}' before it is paid.")
{
    public Guid OrderId { get; } = orderId;
}
