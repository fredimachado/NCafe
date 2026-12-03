using MediatR;
using NCafe.Admin.Domain.Entities;
using NCafe.Admin.Domain.Exceptions;
using NCafe.Core.Repositories;
using System.Text.Json.Serialization;

namespace NCafe.Admin.Domain.Commands;

// The product's stream revision after a write, which the next write sends back.
public sealed record ProductVersion(long Version);

// The PUT body. JsonRequired: a body without version is a 400, not a write at revision 0.
public sealed record ProductChanges(string Name, string Description, decimal Price, [property: JsonRequired] long Version);

public record ChangeProduct(Guid Id, string Name, string Description, decimal Price, long Version) : IRequest<ProductVersion>;

internal sealed class ChangeProductHandler(IRepository repository) : IRequestHandler<ChangeProduct, ProductVersion>
{
    private readonly IRepository _repository = repository;

    public async Task<ProductVersion> Handle(ChangeProduct command, CancellationToken cancellationToken)
    {
        var product = await _repository.GetById<Product>(command.Id, command.Version) ?? throw new ProductNotFound(command.Id);

        product.Change(command.Name, command.Description, command.Price);

        return new ProductVersion(await _repository.Save(product));
    }
}
