using NCafe.Core.Exceptions;

namespace NCafe.Barista.Domain.Exceptions;

public class OrderNotFoundException(Guid orderId)
    : NotFoundException($"Order '{orderId}' was not found.")
{
    public Guid OrderId { get; } = orderId;
}
