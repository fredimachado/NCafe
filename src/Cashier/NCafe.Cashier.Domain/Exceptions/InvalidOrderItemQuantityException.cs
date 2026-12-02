using NCafe.Core.Exceptions;

namespace NCafe.Cashier.Domain.Exceptions;

public class InvalidOrderItemQuantityException(int quantity)
    : InvalidInputException($"The quantity '{quantity}' must be greater than zero.");
