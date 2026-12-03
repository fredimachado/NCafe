using NCafe.Cashier.Domain.Commands;
using NCafe.Cashier.Domain.Entities;
using NCafe.Cashier.Domain.Exceptions;
using Product = NCafe.Cashier.Domain.ReadModels.Product;
using NCafe.Cashier.Domain.ValueObjects;
using NCafe.Core.ReadModels;
using NCafe.Core.Repositories;
using System.Threading;

namespace NCafe.Cashier.Domain.Tests.Commands;

public class AddItemTests
{
    private readonly AddItemToOrderHandler _sut;
    private readonly IRepository _repository;
    private readonly IReadModelRepository<Product> _productRepository;

    public AddItemTests()
    {
        _repository = A.Fake<IRepository>();
        _productRepository = A.Fake<IReadModelRepository<Product>>();
        _sut = new AddItemToOrderHandler(_repository, _productRepository);
    }

    [Fact]
    public async Task ShouldSaveOrder()
    {
        // Arrange
        var orderId = Guid.NewGuid();
        var productId = Guid.NewGuid();
        var quantity = 1;
        var command = new AddItemToOrder(orderId, productId, quantity, 0);

        A.CallTo(() => _repository.GetById<Order>(orderId, 0))
            .Returns(Task.FromResult(new Order(orderId, "cashier-1", DateTimeOffset.UtcNow)));

        A.CallTo(() => _productRepository.GetById(command.ProductId))
            .Returns(new Product { Name = "Latte", Price = 5 });

        // Act
        await _sut.Handle(command, CancellationToken.None);

        // Assert
        A.CallTo(() => _repository.Save(A<Order>.That.Matches(o => o.Id == orderId &&
                                                                   o.Items.Any(i => i.ProductId == productId && i.Quantity == quantity))))
            .MustHaveHappenedOnceExactly();
    }

    [Fact]
    public async Task GivenOrderNotFound_ShouldThrow()
    {
        // Arrange
        var orderId = Guid.NewGuid();
        var productId = Guid.NewGuid();
        var quantity = 1;
        var command = new AddItemToOrder(orderId, productId, quantity, 0);

        // Act
        var exception = await Record.ExceptionAsync(() => _sut.Handle(command, CancellationToken.None));

        // Assert
        exception.ShouldBeOfType<OrderNotFoundException>();
    }

    [Fact]
    public async Task GivenProductNotFound_ShouldThrow()
    {
        // Arrange
        var orderId = Guid.NewGuid();
        var productId = Guid.NewGuid();
        var quantity = 1;
        var command = new AddItemToOrder(orderId, productId, quantity, 0);

        A.CallTo(() => _repository.GetById<Order>(orderId, 0))
            .Returns(Task.FromResult(new Order(orderId, "cashier-1", DateTimeOffset.UtcNow)));

        A.CallTo(() => _productRepository.GetById(command.ProductId))
            .Returns((Product)null);

        // Act
        var exception = await Record.ExceptionAsync(() => _sut.Handle(command, CancellationToken.None));

        // Assert
        exception.ShouldBeOfType<ProductNotFoundException>();
    }

    [Fact]
    public async Task GivenDeletedProduct_ShouldThrow()
    {
        // Arrange
        var orderId = Guid.NewGuid();
        var productId = Guid.NewGuid();
        var command = new AddItemToOrder(orderId, productId, 1, 0);

        A.CallTo(() => _repository.GetById<Order>(orderId, 0))
            .Returns(Task.FromResult(new Order(orderId, "cashier-1", DateTimeOffset.UtcNow)));

        // A tombstone: the catalog keeps only the id of a deleted product.
        A.CallTo(() => _productRepository.GetById(command.ProductId))
            .Returns(new Product { Id = productId, IsDeleted = true });

        // Act
        var exception = await Record.ExceptionAsync(() => _sut.Handle(command, CancellationToken.None));

        // Assert
        exception.ShouldBeOfType<ProductNotFoundException>();
        A.CallTo(() => _repository.Save(A<Order>._)).MustNotHaveHappened();
    }

    [Fact]
    public async Task GivenNotNewOrder_ShouldThrow()
    {
        // Arrange
        var orderId = Guid.NewGuid();
        var order = new Order(orderId, "cashier-1", DateTimeOffset.UtcNow);
        var productId = Guid.NewGuid();
        var quantity = 1;
        var command = new AddItemToOrder(orderId, productId, quantity, 0);

        order.AddItem(new OrderItem(Guid.NewGuid(), "Latte", 1, 5));
        order.PlaceOrder(new Customer("John Doe"), DateTimeOffset.UtcNow);

        A.CallTo(() => _repository.GetById<Order>(orderId, 0))
            .Returns(Task.FromResult(order));

        A.CallTo(() => _productRepository.GetById(command.ProductId))
            .Returns(new Product { Name = "Latte", Price = 5 });

        // Act
        var exception = await Record.ExceptionAsync(() => _sut.Handle(command, CancellationToken.None));

        // Assert
        exception.ShouldBeOfType<CannotAddItemToOrderException>();
    }

    [Fact]
    public async Task LoadsAtTheCommandVersionAndReturnsTheNewOne()
    {
        // Arrange
        var orderId = Guid.NewGuid();
        var productId = Guid.NewGuid();
        A.CallTo(() => _repository.GetById<Order>(orderId, 3))
            .Returns(new Order(orderId, "cashier-1", DateTimeOffset.UtcNow));
        A.CallTo(() => _productRepository.GetById(productId))
            .Returns(new Product { Name = "Latte", Price = 5 });
        A.CallTo(() => _repository.Save(A<Order>._)).Returns(4L);

        // Act
        var result = await _sut.Handle(new AddItemToOrder(orderId, productId, 1, 3), CancellationToken.None);

        // Assert
        result.ShouldBe(new AddedLine(4, "Latte", 5));
        A.CallTo(() => _repository.GetById<Order>(orderId, 3)).MustHaveHappenedOnceExactly();
    }

    [Fact]
    public async Task AddToAnExistingLine_ReturnsTheLinesStoredNameAndPrice()
    {
        // Arrange
        var orderId = Guid.NewGuid();
        var productId = Guid.NewGuid();
        var order = new Order(orderId, "cashier-1", DateTimeOffset.UtcNow);
        order.AddItem(new OrderItem(productId, "Latte", 1, 4m));
        A.CallTo(() => _repository.GetById<Order>(orderId, 1)).Returns(order);
        A.CallTo(() => _productRepository.GetById(productId)).Returns(new Product { Name = "Flat white", Price = 5m });
        A.CallTo(() => _repository.Save(A<Order>._)).Returns(2L);

        // Act
        var result = await _sut.Handle(new AddItemToOrder(orderId, productId, 1, 1), CancellationToken.None);

        // Assert
        result.ShouldBe(new AddedLine(2, "Latte", 4m));
    }
}
