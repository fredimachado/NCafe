using NCafe.Core.Exceptions;

namespace NCafe.Cashier.Domain.Exceptions;

public class CannotPlaceEmptyOrderException(Guid orderId)
    : ConflictException($"Cannot place order '{orderId}' when item list is empty.")
{
    public Guid OrderId { get; } = orderId;
}
