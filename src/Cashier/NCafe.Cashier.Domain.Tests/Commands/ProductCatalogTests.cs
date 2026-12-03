using NCafe.Cashier.Domain.Commands;
using NCafe.Cashier.Domain.Entities;
using NCafe.Cashier.Domain.Exceptions;
using NCafe.Cashier.Domain.Queries;
using Product = NCafe.Cashier.Domain.ReadModels.Product;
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
    private readonly RecordProductInCatalogHandler _record;
    private readonly RemoveProductFromCatalogHandler _remove;
    private readonly Guid _productId = Guid.NewGuid();

    public ProductCatalogTests()
    {
        _record = new RecordProductInCatalogHandler(_catalog);
        _remove = new RemoveProductFromCatalogHandler(_catalog);
    }

    [Fact]
    public async Task Created_ListsProduct()
    {
        await Deliver('C');

        var product = (await _catalog.GetById(_productId)).ShouldNotBeNull();
        (product.Name, product.Description, product.Price, product.Version, product.IsDeleted)
            .ShouldBe(("Latte", "Espresso and milk", 3.5m, 0L, false));
    }

    // Every distinct order of these deliveries: C = create v0, 1 = change v1, 2 = change v2, D = delete v3.
    public static TheoryData<string> OrdersWithoutADelete => new(
        new[] { "C12", "C112", "C122", "CC12", "12", "21", "2C1" }.SelectMany(Permutations).Distinct());

    [Theory]
    [MemberData(nameof(OrdersWithoutADelete))]
    public async Task AnyOrder_EndsAtTheHighestRevisionDelivered(string deliveries)
    {
        foreach (var delivery in deliveries)
        {
            await Deliver(delivery);
        }

        var product = (await _catalog.GetById(_productId)).ShouldNotBeNull();
        (product.Name, product.Description, product.Price, product.Version, product.IsDeleted)
            .ShouldBe(("Flat white", "Velvet milk", 4.2m, 2L, false));
    }

    public static TheoryData<string> OrdersWithADelete => new(
        new[] { "C12D", "C12DD", "CC1D", "2D1C", "D" }.SelectMany(Permutations).Distinct());

    [Theory]
    [MemberData(nameof(OrdersWithADelete))]
    public async Task AnyOrderWithADelete_EndsDeleted(string deliveries)
    {
        foreach (var delivery in deliveries)
        {
            await Deliver(delivery);
        }

        var product = (await _catalog.GetById(_productId)).ShouldNotBeNull();
        product.IsDeleted.ShouldBeTrue();
        product.Version.ShouldBe(3);
        (await new GetProductsHandler(_catalog).Handle(new GetProducts(), CancellationToken.None)).ShouldBeEmpty();
    }

    [Fact]
    public async Task DeleteTakesEffectForNewAddsWhenApplied()
    {
        var order = new Order(Guid.NewGuid(), "cashier-1", DateTimeOffset.UtcNow);
        var repository = A.Fake<IRepository>();
        A.CallTo(() => repository.GetById<Order>(order.Id, A<long>._)).Returns(order);
        var addItem = new AddItemToOrderHandler(repository, _catalog);

        await Deliver('C');
        await addItem.Handle(new AddItemToOrder(order.Id, _productId, 2, 0), CancellationToken.None);
        await Deliver('D');

        await Should.ThrowAsync<ProductNotFoundException>(
            () => addItem.Handle(new AddItemToOrder(order.Id, _productId, 1, 1), CancellationToken.None));
        var line = order.Items.ShouldHaveSingleItem();
        line.Name.ShouldBe("Latte");
        line.Price.ShouldBe(3.5m);
        line.Quantity.ShouldBe(2);
        order.PlaceOrder(new Customer("John Doe"), DateTimeOffset.UtcNow);
    }

    [Fact]
    public async Task PriceChange_KeepsLinesOnAnOpenOrder_AndPricesNewLines()
    {
        var repository = A.Fake<IRepository>();
        var open = new Order(Guid.NewGuid(), "cashier-1", DateTimeOffset.UtcNow);
        var next = new Order(Guid.NewGuid(), "cashier-1", DateTimeOffset.UtcNow);
        A.CallTo(() => repository.GetById<Order>(open.Id, A<long>._)).Returns(open);
        A.CallTo(() => repository.GetById<Order>(next.Id, A<long>._)).Returns(next);
        var addItem = new AddItemToOrderHandler(repository, _catalog);

        await Record("Latte", "", 3.5m, 0);
        await addItem.Handle(new AddItemToOrder(open.Id, _productId, 2, 0), CancellationToken.None);
        await Record("Latte", "", 4.0m, 1);
        await addItem.Handle(new AddItemToOrder(open.Id, _productId, 1, 1), CancellationToken.None);
        await addItem.Handle(new AddItemToOrder(next.Id, _productId, 1, 0), CancellationToken.None);

        var line = open.Items.ShouldHaveSingleItem();
        (line.Price, line.Quantity).ShouldBe((3.5m, 3));
        next.Items.ShouldHaveSingleItem().Price.ShouldBe(4.0m);
    }

    public static TheoryData<Guid, string, string, decimal, long> InvalidRecords => new()
    {
        { Guid.Empty, "Latte", "", 3.5m, 0 },
        { Guid.NewGuid(), null, "", 3.5m, 0 },
        { Guid.NewGuid(), " ", "", 3.5m, 0 },
        { Guid.NewGuid(), "", "", 3.5m, 0 },
        { Guid.NewGuid(), "Latte", null, 3.5m, 0 },
        { Guid.NewGuid(), "Latte", "", 0m, 0 },
        { Guid.NewGuid(), "Latte", "", -1m, 0 },
        { Guid.NewGuid(), "Latte", "", 3.5m, -1 },
    };

    [Theory]
    [MemberData(nameof(InvalidRecords))]
    public async Task InvalidRecord_Throws_AndStoresNothing(Guid id, string name, string description, decimal price, long version)
    {
        await Should.ThrowAsync<ArgumentException>(
            () => _record.Handle(new RecordProductInCatalog(id, name, description, price, version), CancellationToken.None));

        (await _catalog.GetAll()).ShouldBeEmpty();
    }

    [Theory]
    [InlineData(true, 3)]
    [InlineData(false, -1)]
    public async Task DeleteWithEmptyIdOrNegativeVersion_Throws(bool emptyId, long version)
    {
        var id = emptyId ? Guid.Empty : _productId;

        await Should.ThrowAsync<ArgumentException>(
            () => _remove.Handle(new RemoveProductFromCatalog(id, version), CancellationToken.None));

        (await _catalog.GetAll()).ShouldBeEmpty();
    }

    private Task Deliver(char delivery) => delivery switch
    {
        'C' => Record("Latte", "Espresso and milk", 3.5m, 0),
        '1' => Record("Latte", "Double shot", 4.0m, 1),
        '2' => Record("Flat white", "Velvet milk", 4.2m, 2),
        'D' => _remove.Handle(new RemoveProductFromCatalog(_productId, 3), CancellationToken.None),
        _ => throw new ArgumentOutOfRangeException(nameof(delivery)),
    };

    private Task Record(string name, string description, decimal price, long version) =>
        _record.Handle(new RecordProductInCatalog(_productId, name, description, price, version), CancellationToken.None);

    private static IEnumerable<string> Permutations(string items) => items.Length <= 1
        ? [items]
        : items.SelectMany((item, i) => Permutations(items.Remove(i, 1)).Select(rest => item + rest));

    // The writer's semantics: the stored model is replaced only by a higher version.
    private sealed class InMemoryCatalog : IReadModelWriter<Product>, IReadModelRepository<Product>
    {
        private readonly Dictionary<Guid, Product> _products = [];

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
