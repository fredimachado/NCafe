using NCafe.Core.Exceptions;

namespace NCafe.Admin.Domain.Exceptions;

public class InvalidProductNameException : InvalidInputException
{
    public InvalidProductNameException() : base("The product name must not be null or empty.")
    {
    }

    public InvalidProductNameException(int maxLength) : base($"The product name must be at most {maxLength} characters.")
    {
    }
}
