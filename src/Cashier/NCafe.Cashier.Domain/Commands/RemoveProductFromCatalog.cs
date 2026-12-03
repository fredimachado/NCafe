using Ardalis.GuardClauses;
using MediatR;
using NCafe.Cashier.Domain.ReadModels;
using NCafe.Core.ReadModels;

namespace NCafe.Cashier.Domain.Commands;

public record RemoveProductFromCatalog(Guid Id, long Version) : IRequest;

internal sealed class RemoveProductFromCatalogHandler(IReadModelWriter<Product> products) : IRequestHandler<RemoveProductFromCatalog>
{
    // The delete is the last revision of a product (Admin refuses anything after it), so its tombstone outranks every
    // create and edit, however late they arrive.
    public Task Handle(RemoveProductFromCatalog command, CancellationToken cancellationToken) =>
        products.PutIfNewer(new Product
        {
            Id = Guard.Against.Default(command.Id),
            IsDeleted = true,
            Version = Guard.Against.Negative(command.Version),
        });
}
