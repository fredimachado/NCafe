using Ardalis.GuardClauses;
using MediatR;
using NCafe.Cashier.Domain.ReadModels;
using NCafe.Core.ReadModels;

namespace NCafe.Cashier.Domain.Commands;

public record RemoveProductFromCatalog(Guid Id) : IRequest;

internal sealed class RemoveProductFromCatalogHandler(IReadModelWriter<Product> products) : IRequestHandler<RemoveProductFromCatalog>
{
    // Deleted is terminal, so the tombstone replaces whatever is stored and a later create cannot list it again.
    public Task Handle(RemoveProductFromCatalog command, CancellationToken cancellationToken) =>
        products.Put(new Product { Id = Guard.Against.Default(command.Id), IsDeleted = true });
}
