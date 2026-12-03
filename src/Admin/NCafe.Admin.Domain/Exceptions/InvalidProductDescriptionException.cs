using NCafe.Core.Exceptions;

namespace NCafe.Admin.Domain.Exceptions;

public class InvalidProductDescriptionException(int maxLength)
    : InvalidInputException($"The product description must be at most {maxLength} characters.");
