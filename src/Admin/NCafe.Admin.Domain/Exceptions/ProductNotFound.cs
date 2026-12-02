using NCafe.Core.Exceptions;

namespace NCafe.Admin.Domain.Exceptions;

public class ProductNotFound(Guid id) : NotFoundException($"Product with id '{id}' was not found.");
