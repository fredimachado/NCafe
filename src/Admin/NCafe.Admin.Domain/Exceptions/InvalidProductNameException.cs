using NCafe.Core.Exceptions;

namespace NCafe.Admin.Domain.Exceptions;

public class InvalidProductNameException : InvalidInputException
{
    public InvalidProductNameException() : base("The product name must not be null or empty.")
    {
    }
}
