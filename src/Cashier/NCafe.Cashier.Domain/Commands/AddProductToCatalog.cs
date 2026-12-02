using Ardalis.GuardClauses;
using MediatR;
using NCafe.Cashier.Domain.ReadModels;
using NCafe.Core.ReadModels;

namespace NCafe.Cashier.Domain.Commands;

public record AddProductToCatalog(Guid Id, string Name, decimal Price) : IRequest;

internal sealed class AddProductToCatalogHandler(IReadModelWriter<Product> products) : IRequestHandler<AddProductToCatalog>
{
    public Task Handle(AddProductToCatalog command, CancellationToken cancellationToken)
    {
        // Admin's message is outside data: check it here. ArgumentException dead-letters the message (MessageFailure).
        var product = new Product
        {
            Id = Guard.Against.Default(command.Id),
            Name = Guard.Against.NullOrWhiteSpace(command.Name),
            Price = Guard.Against.NegativeOrZero(command.Price),
        };
        // Absent -> listed. A listed product, or the tombstone of a delete that arrived first, stays as it is.
        return products.AddIfAbsent(product);
    }
}
