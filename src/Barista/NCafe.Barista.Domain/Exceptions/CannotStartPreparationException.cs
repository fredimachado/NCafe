using NCafe.Core.Exceptions;

namespace NCafe.Barista.Domain.Exceptions;

public class CannotStartPreparationException(Guid orderId)
    : ConflictException($"Cannot start preparing order '{orderId}' when it is completed.")
{
    public Guid OrderId { get; } = orderId;
}
