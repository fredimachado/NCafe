using NCafe.Core.Exceptions;

namespace NCafe.Barista.Domain.Exceptions;

public class CannotPrepareCanceledOrderException(Guid orderId)
    : ConflictException($"Order '{orderId}' was canceled.")
{
    public Guid OrderId { get; } = orderId;
}
