using NCafe.Core.Exceptions;

namespace NCafe.Cashier.Domain.Exceptions;

public class InvalidCustomerNameException()
    : InvalidInputException("The customer name must have at least 2 characters.");
