using FakeItEasy;
using NCafe.Admin.Worker.Projections;
using NCafe.Admin.Domain.Events;
using NCafe.Admin.Domain.ReadModels;
using NCafe.Core.Projections;
using Shouldly;
using ProductEntity = NCafe.Admin.Domain.Entities.Product;

namespace NCafe.Admin.Worker.Tests;

public class ProductProjectionServiceTests
{
    private readonly IProjectionService<Product> _projection = A.Fake<IProjectionService<Product>>();
    private Func<ProductCreated, Product>? _onCreated;
    private GetModelId<ProductChanged>? _changedId;
    private ModelUpdate<ProductChanged, Product>? _onChanged;

    public ProductProjectionServiceTests()
    {
        A.CallTo(() => _projection.OnCreate(A<Func<ProductCreated, Product>>._))
            .Invokes((Func<ProductCreated, Product> handler) => _onCreated = handler);
        A.CallTo(() => _projection.OnUpdate(A<GetModelId<ProductChanged>>._, A<ModelUpdate<ProductChanged, Product>>._))
            .Invokes((GetModelId<ProductChanged> getId, ModelUpdate<ProductChanged, Product> update) =>
            {
                _changedId = getId;
                _onChanged = update;
            });

        _ = new ProductProjectionService(_projection);
    }

    [Fact]
    public void ProductCreated_BuildsTheModelWithItsDescription()
    {
        var id = Guid.NewGuid();
        var created = (ProductCreated)new ProductEntity(id, "Latte", "Espresso and steamed milk", 3.5m).GetPendingEvents().Single();

        var model = _onCreated.ShouldNotBeNull()(created);

        (model.Id, model.Name, model.Description, model.Price, model.IsDeleted)
            .ShouldBe((id, "Latte", "Espresso and steamed milk", 3.5m, false));
    }

    [Fact]
    public void ProductChanged_SetsNameDescriptionAndPrice()
    {
        var id = Guid.NewGuid();
        var product = new ProductEntity(id, "Latte", "Espresso and steamed milk", 3.5m);
        product.Change("Flat white", "Velvet milk", 4.2m);
        var changed = (ProductChanged)product.GetPendingEvents().Last();
        var model = new Product { Id = id, Name = "Latte", Description = "Espresso and steamed milk", Price = 3.5m };

        _changedId.ShouldNotBeNull()(changed).ShouldBe(id);
        _onChanged.ShouldNotBeNull()(changed, model);

        (model.Name, model.Description, model.Price, model.IsDeleted).ShouldBe(("Flat white", "Velvet milk", 4.2m, false));
    }
}
