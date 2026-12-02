using NCafe.Core.Exceptions;

namespace NCafe.Cashier.Domain.Exceptions;

public class InvalidOrderCreatorException()
    : InvalidInputException("The order creator must not be null or empty.");
