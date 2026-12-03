using MediatR;
using NCafe.Cashier.Domain.Entities;
using NCafe.Cashier.Domain.Exceptions;
using Product = NCafe.Cashier.Domain.ReadModels.Product;
using NCafe.Cashier.Domain.ValueObjects;
using NCafe.Core.ReadModels;
using NCafe.Core.Repositories;
using System.Text.Json.Serialization;

namespace NCafe.Cashier.Domain.Commands;

// The order's stream revision after a write, which the next write sends back.
public sealed record OrderVersion(long Version);

// The order's revision after the write, and the line as the order now stores it; the cart shows these.
public sealed record AddedLine(long Version, string Name, decimal UnitPrice);

// JsonRequired: a body without version is a 400, not a write at revision 0.
public record AddItemToOrder(Guid OrderId, Guid ProductId, int Quantity, [property: JsonRequired] long Version)
    : IRequest<AddedLine>;

internal sealed class AddItemToOrderHandler(
    IRepository repository,
    IReadModelRepository<Product> productReadRepository) : IRequestHandler<AddItemToOrder, AddedLine>
{
    private readonly IRepository _repository = repository;
    private readonly IReadModelRepository<Product> _productReadRepository = productReadRepository;

    public async Task<AddedLine> Handle(AddItemToOrder command, CancellationToken cancellationToken)
    {
        var order = await _repository.GetById<Order>(command.OrderId, command.Version) ?? throw new OrderNotFoundException(command.OrderId);
        var product = await _productReadRepository.GetById(command.ProductId);
        // Edits and deletes take effect for new lines once applied to the catalog; lines already on an order keep their
        // own name and price.
        if (product is null or { IsDeleted: true })
        {
            throw new ProductNotFoundException(command.ProductId);
        }

        order.AddItem(new OrderItem(command.ProductId, product.Name, command.Quantity, product.Price));

        var version = await _repository.Save(order);
        var line = order.Items.Single(i => i.ProductId == command.ProductId);
        return new AddedLine(version, line.Name, line.Price);
    }
}
