using NCafe.Cashier.Domain.Queries;
using NCafe.Cashier.Domain.ReadModels;
using NCafe.Core.ReadModels;
using System.Threading;

namespace NCafe.Cashier.Domain.Tests.Queries;

public class GetProductsTests
{
    private readonly GetProductsHandler _sut;
    private readonly IReadModelRepository<Product> _productRepository;

    public GetProductsTests()
    {
        _productRepository = A.Fake<IReadModelRepository<Product>>();
        _sut = new GetProductsHandler(_productRepository);
    }

    [Fact]
    public async Task ShouldReturnOnlyProductsThatAreNotDeleted()
    {
        // Arrange
        var deleted = new Product { Id = Guid.NewGuid(), Name = "Latte", Price = 4.5m, IsDeleted = true };
        var live = new Product { Id = Guid.NewGuid(), Name = "Mocha", Price = 5m };

        A.CallTo(() => _productRepository.GetAll())
            .Returns(new[] { deleted, live });

        // Act
        var result = await _sut.Handle(new GetProducts(), CancellationToken.None);

        // Assert
        result.ShouldBe([live]);
    }
}
