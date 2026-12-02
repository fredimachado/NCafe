namespace NCafe.Core.Exceptions;

public abstract class DomainException : Exception
{
    // Outside NCafe.Core and its friend NCafe.Infrastructure, domain exceptions must pick a category.
    private protected DomainException(string message) : base(message)
    {
    }
}
