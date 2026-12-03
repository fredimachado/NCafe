using NCafe.Admin.Domain.Commands;
using NCafe.Admin.Domain.Entities;
using NCafe.Admin.Domain.Exceptions;
using NCafe.Core.Repositories;
using System.Threading;

namespace NCafe.Admin.Domain.Tests.Commands;

public class ChangeProductTests
{
    private readonly ChangeProductHandler _sut;
    private readonly IRepository _repository;

    public ChangeProductTests()
    {
        _repository = A.Fake<IRepository>();
        _sut = new ChangeProductHandler(_repository);
    }

    [Fact]
    public async Task Change_LoadsAtTheCommandVersion_SavesTheChange_AndReturnsTheSavedRevision()
    {
        // Arrange
        var id = Guid.NewGuid();
        A.CallTo(() => _repository.GetById<Product>(id, 3)).Returns(new Product(id, "Latte", "", 3));
        A.CallTo(() => _repository.Save(A<Product>._)).Returns(4);

        // Act
        var result = await _sut.Handle(new ChangeProduct(id, "Flat white", "Velvet milk", 4.2m, 3), CancellationToken.None);

        // Assert
        result.ShouldBe(new ProductVersion(4));
        A.CallTo(() => _repository.GetById<Product>(id, 3)).MustHaveHappenedOnceExactly();
        A.CallTo(() => _repository.Save(A<Product>.That.Matches(
                p => p.Id == id && p.Name == "Flat white" && p.Description == "Velvet milk" && p.Price == 4.2m)))
            .MustHaveHappenedOnceExactly();
    }

    [Fact]
    public async Task Change_UnknownProduct_ThrowsProductNotFound()
    {
        // Arrange
        var id = Guid.NewGuid();
        A.CallTo(() => _repository.GetById<Product>(id, 0)).Returns((Product)null);

        // Act
        var exception = await Record.ExceptionAsync(
            () => _sut.Handle(new ChangeProduct(id, "Latte", "", 3, 0), CancellationToken.None));

        // Assert
        exception.ShouldBeOfType<ProductNotFound>();
        A.CallTo(() => _repository.Save(A<Product>._)).MustNotHaveHappened();
    }

    [Fact]
    public async Task Change_DeletedProductAtTheVersionTheScreenSent_ThrowsProductNotFound()
    {
        // Arrange
        var id = Guid.NewGuid();
        var deleted = new Product(id, "Latte", "", 3);
        deleted.Delete();
        A.CallTo(() => _repository.GetById<Product>(id, 1)).Returns(deleted);

        // Act
        var exception = await Record.ExceptionAsync(
            () => _sut.Handle(new ChangeProduct(id, "Latte", "", 4, 1), CancellationToken.None));

        // Assert
        exception.ShouldBeOfType<ProductNotFound>();
        A.CallTo(() => _repository.Save(A<Product>._)).MustNotHaveHappened();
    }
}
