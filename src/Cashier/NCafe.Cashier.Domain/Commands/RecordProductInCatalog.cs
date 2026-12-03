using Ardalis.GuardClauses;
using MediatR;
using NCafe.Cashier.Domain.ReadModels;
using NCafe.Core.ReadModels;

namespace NCafe.Cashier.Domain.Commands;

// A product as Admin stated it at one revision, from a create or an edit.
public record RecordProductInCatalog(Guid Id, string Name, string Description, decimal Price, long Version) : IRequest;

internal sealed class RecordProductInCatalogHandler(IReadModelWriter<Product> products) : IRequestHandler<RecordProductInCatalog>
{
    public Task Handle(RecordProductInCatalog command, CancellationToken cancellationToken)
    {
        // Admin's message is outside data: check it here. ArgumentException dead-letters the message (MessageFailure).
        var product = new Product
        {
            Id = Guard.Against.Default(command.Id),
            Name = Guard.Against.NullOrWhiteSpace(command.Name),
            Description = Guard.Against.Null(command.Description),
            Price = Guard.Against.NegativeOrZero(command.Price),
            Version = Guard.Against.Negative(command.Version),
        };
        // A create or an edit carries the whole product at one Admin revision; the highest revision wins, so a late
        // create or an older edit leaves a newer entry, and a tombstone, as it is.
        return products.PutIfNewer(product);
    }
}
