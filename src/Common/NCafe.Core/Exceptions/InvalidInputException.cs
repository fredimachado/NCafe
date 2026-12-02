namespace NCafe.Core.Exceptions;

public abstract class InvalidInputException(string message) : DomainException(message);
