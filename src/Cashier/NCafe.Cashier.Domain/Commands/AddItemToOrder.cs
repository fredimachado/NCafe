using MediatR;
using NCafe.Cashier.Domain.Entities;
using NCafe.Cashier.Domain.Exceptions;
using NCafe.Cashier.Domain.ReadModels;
using NCafe.Cashier.Domain.ValueObjects;
using NCafe.Core.ReadModels;
using NCafe.Core.Repositories;
using System.Text.Json.Serialization;

namespace NCafe.Cashier.Domain.Commands;

// The order's stream revision after a write, which the next write sends back.
public sealed record OrderVersion(long Version);

// JsonRequired: a body without version is a 400, not a write at revision 0.
public record AddItemToOrder(Guid OrderId, Guid ProductId, int Quantity, [property: JsonRequired] long Version)
    : IRequest<OrderVersion>;

internal sealed class AddItemToOrderHandler(
    IRepository repository,
    IReadModelRepository<Product> productReadRepository) : IRequestHandler<AddItemToOrder, OrderVersion>
{
    private readonly IRepository _repository = repository;
    private readonly IReadModelRepository<Product> _productReadRepository = productReadRepository;

    public async Task<OrderVersion> Handle(AddItemToOrder command, CancellationToken cancellationToken)
    {
        var order = await _repository.GetById<Order>(command.OrderId, command.Version) ?? throw new OrderNotFoundException(command.OrderId);
        var product = await _productReadRepository.GetById(command.ProductId);
        // Deleted takes effect for new adds once the tombstone is visible in the catalog; lines already on an order keep
        // their own name and price.
        if (product is null or { IsDeleted: true })
        {
            throw new ProductNotFoundException(command.ProductId);
        }

        order.AddItem(new OrderItem(command.ProductId, product.Name, command.Quantity, product.Price));

        return new OrderVersion(await _repository.Save(order));
    }
}
