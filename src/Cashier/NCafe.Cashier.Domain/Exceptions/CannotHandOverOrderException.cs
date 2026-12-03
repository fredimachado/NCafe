using NCafe.Core.Exceptions;

namespace NCafe.Cashier.Domain.Exceptions;

public class CannotHandOverOrderException(Guid orderId)
    : ConflictException($"Cannot hand over order '{orderId}' before it is ready.")
{
    public Guid OrderId { get; } = orderId;
}
