namespace NCafe.Core.Exceptions;

public abstract class NotFoundException(string message) : DomainException(message);
