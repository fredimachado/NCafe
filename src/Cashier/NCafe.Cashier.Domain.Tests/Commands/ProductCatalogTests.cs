using NCafe.Cashier.Domain.Commands;
using NCafe.Cashier.Domain.Entities;
using NCafe.Cashier.Domain.Exceptions;
using NCafe.Cashier.Domain.ReadModels;
using NCafe.Cashier.Domain.ValueObjects;
using NCafe.Core.ReadModels;
using NCafe.Core.Repositories;
using System.Collections.Generic;
using System.Threading;

namespace NCafe.Cashier.Domain.Tests.Commands;

// Drives the real catalog handlers against an in-memory catalog with the writer's semantics, so the order in which
// product messages arrive can be tried exhaustively.
public class ProductCatalogTests
{
    private readonly InMemoryCatalog _catalog = new();
    private readonly AddProductToCatalogHandler _add;
    private readonly RemoveProductFromCatalogHandler _remove;
    private readonly Guid _productId = Guid.NewGuid();

    public ProductCatalogTests()
    {
        _add = new AddProductToCatalogHandler(_catalog);
        _remove = new RemoveProductFromCatalogHandler(_catalog);
    }

    [Fact]
    public async Task Created_ListsProduct()
    {
        await Create();

        var product = (await _catalog.GetById(_productId)).ShouldNotBeNull();
        product.Name.ShouldBe("Latte");
        product.Price.ShouldBe(3.5m);
        product.IsDeleted.ShouldBeFalse();
    }

    // Every distinct order of these deliveries (C = create, D = delete).
    public static TheoryData<string> OrdersWithADelete => new(
        new[] { "CD", "CCD", "CDD", "CDCD" }.SelectMany(Permutations).Distinct());

    [Theory]
    [MemberData(nameof(OrdersWithADelete))]
    public async Task AnyOrderWithADelete_EndsDeleted(string deliveries)
    {
        foreach (var delivery in deliveries)
        {
            await (delivery == 'C' ? Create() : Delete());
        }

        (await _catalog.GetById(_productId)).ShouldNotBeNull().IsDeleted.ShouldBeTrue();
    }

    [Fact]
    public async Task CreatedTwice_KeepsOneListedProduct()
    {
        await Create();
        await Create();

        (await _catalog.GetAll()).ShouldHaveSingleItem().IsDeleted.ShouldBeFalse();
    }

    [Fact]
    public async Task DeleteTakesEffectForNewAddsWhenApplied()
    {
        var order = new Order(Guid.NewGuid(), "cashier-1", DateTimeOffset.UtcNow);
        var repository = A.Fake<IRepository>();
        A.CallTo(() => repository.GetById<Order>(order.Id, A<long>._)).Returns(order);
        var addItem = new AddItemToOrderHandler(repository, _catalog);

        await Create();
        await addItem.Handle(new AddItemToOrder(order.Id, _productId, 2, 0), CancellationToken.None);
        await Delete();

        await Should.ThrowAsync<ProductNotFoundException>(
            () => addItem.Handle(new AddItemToOrder(order.Id, _productId, 1, 1), CancellationToken.None));
        var line = order.Items.ShouldHaveSingleItem();
        line.Name.ShouldBe("Latte");
        line.Price.ShouldBe(3.5m);
        line.Quantity.ShouldBe(2);
        order.PlaceOrder(new Customer("John Doe"), DateTimeOffset.UtcNow);
    }

    public static TheoryData<Guid, string, decimal> InvalidCreates => new()
    {
        { Guid.Empty, "Latte", 3.5m },
        { Guid.NewGuid(), null, 3.5m },
        { Guid.NewGuid(), " ", 3.5m },
        { Guid.NewGuid(), "Latte", 0m },
        { Guid.NewGuid(), "Latte", -1m },
    };

    [Theory]
    [MemberData(nameof(InvalidCreates))]
    public async Task InvalidCreate_Throws_AndStoresNothing(Guid id, string name, decimal price)
    {
        await Should.ThrowAsync<ArgumentException>(
            () => _add.Handle(new AddProductToCatalog(id, name, price), CancellationToken.None));

        (await _catalog.GetAll()).ShouldBeEmpty();
    }

    [Fact]
    public async Task DeleteWithEmptyId_Throws()
    {
        await Should.ThrowAsync<ArgumentException>(
            () => _remove.Handle(new RemoveProductFromCatalog(Guid.Empty), CancellationToken.None));

        (await _catalog.GetAll()).ShouldBeEmpty();
    }

    private Task Create() => _add.Handle(new AddProductToCatalog(_productId, "Latte", 3.5m), CancellationToken.None);

    private Task Delete() => _remove.Handle(new RemoveProductFromCatalog(_productId), CancellationToken.None);

    private static IEnumerable<string> Permutations(string items) => items.Length <= 1
        ? [items]
        : items.SelectMany((item, i) => Permutations(items.Remove(i, 1)).Select(rest => item + rest));

    // The writer's semantics: AddIfAbsent keeps a stored entry, Put replaces it.
    private sealed class InMemoryCatalog : IReadModelWriter<Product>, IReadModelRepository<Product>
    {
        private readonly Dictionary<Guid, Product> _products = [];

        public Task AddIfAbsent(Product model)
        {
            _products.TryAdd(model.Id, model);
            return Task.CompletedTask;
        }

        public Task Put(Product model)
        {
            _products[model.Id] = model;
            return Task.CompletedTask;
        }

        public Task PutIfNewer(Product model)
        {
            if (!_products.TryGetValue(model.Id, out var stored) || stored.Version < model.Version)
            {
                _products[model.Id] = model;
            }

            return Task.CompletedTask;
        }

        public Task<Product> GetById(Guid id) => Task.FromResult(_products.GetValueOrDefault(id));

        public Task<IReadOnlyList<Product>> GetAll() => Task.FromResult<IReadOnlyList<Product>>([.. _products.Values]);
    }
}
