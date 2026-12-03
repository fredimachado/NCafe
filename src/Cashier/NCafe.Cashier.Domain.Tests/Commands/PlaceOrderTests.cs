using Microsoft.Extensions.Time.Testing;
using NCafe.Cashier.Domain.Commands;
using NCafe.Cashier.Domain.Entities;
using NCafe.Cashier.Domain.Exceptions;
using NCafe.Cashier.Domain.ValueObjects;
using NCafe.Core.Repositories;
using System.Threading;

namespace NCafe.Cashier.Domain.Tests.Commands;

public class PlaceOrderTests
{
    private readonly PlaceOrderHandler _sut;
    private readonly IRepository _repository;
    private readonly FakeTimeProvider _timeProvider;

    public PlaceOrderTests()
    {
        _repository = A.Fake<IRepository>();
        _timeProvider = new FakeTimeProvider();
        _sut = new PlaceOrderHandler(_repository, _timeProvider);
    }

    [Fact]
    public async Task PlaceOrder_ShouldSaveOrder()
    {
        // Arrange
        var orderId = Guid.NewGuid();
        var order = new Order(orderId, "cashier-1", DateTimeOffset.UtcNow);
        var placedAt = DateTimeOffset.UtcNow;
        var customer = new Customer("John Doe");
        var command = new PlaceOrder(orderId, customer, 0);

        _timeProvider.SetUtcNow(placedAt);

        A.CallTo(() => _repository.GetById<Order>(orderId, 0))
            .Returns(Task.FromResult(order));

        order.AddItem(new OrderItem(Guid.NewGuid(), "Latte", 1, 5));

        // Act
        await _sut.Handle(command, CancellationToken.None);

        // Assert
        A.CallTo(() => _repository.Save(A<Order>.That.Matches(o => o.Status == OrderStatus.Placed &&
                                                                   o.Customer == customer &&
                                                                   o.PlacedAt == placedAt)))
            .MustHaveHappenedOnceExactly();
    }

    [Fact]
    public async Task PlaceOrder_ReturnsTheSavedVersionAndTheOrderTotal()
    {
        // Arrange
        var orderId = Guid.NewGuid();
        var order = new Order(orderId, "cashier-1", DateTimeOffset.UtcNow);
        order.AddItem(new OrderItem(Guid.NewGuid(), "Latte", 2, 4.5m));
        A.CallTo(() => _repository.GetById<Order>(orderId, 2)).Returns(order);
        A.CallTo(() => _repository.Save(order)).Returns(3L);

        // Act
        var placed = await _sut.Handle(new PlaceOrder(orderId, new Customer("John Doe"), 2), CancellationToken.None);

        // Assert
        placed.ShouldBe(new PlacedOrder(3, 9m));
    }

    [Fact]
    public async Task GivenNotNewOrder_ShouldThrow()
    {
        // Arrange
        var orderId = Guid.NewGuid();
        var order = new Order(orderId, "cashier-1", DateTimeOffset.UtcNow);
        var customer = new Customer("John Doe");
        var command = new PlaceOrder(orderId, customer, 0);

        order.AddItem(new OrderItem(Guid.NewGuid(), "Latte", 1, 5));
        order.PlaceOrder(new Customer("John Doe"), DateTimeOffset.UtcNow);

        A.CallTo(() => _repository.GetById<Order>(orderId, 0))
            .Returns(Task.FromResult(order));

        // Act
        var exception = await Record.ExceptionAsync(() => _sut.Handle(command, CancellationToken.None));

        // Assert
        exception.ShouldBeOfType<CannotPlaceOrderException>();
    }

    [Fact]
    public async Task GivenNoItemAdded_ShouldThrow()
    {
        // Arrange
        var orderId = Guid.NewGuid();
        var order = new Order(orderId, "cashier-1", DateTimeOffset.UtcNow);
        var customer = new Customer("John Doe");
        var command = new PlaceOrder(orderId, customer, 0);

        A.CallTo(() => _repository.GetById<Order>(orderId, 0))
            .Returns(Task.FromResult(order));

        // Act
        var exception = await Record.ExceptionAsync(() => _sut.Handle(command, CancellationToken.None));

        // Assert
        exception.ShouldBeOfType<CannotPlaceEmptyOrderException>();
    }

    [Fact]
    public async Task LoadsAtTheCommandVersion()
    {
        // Arrange
        var orderId = Guid.NewGuid();
        var order = new Order(orderId, "cashier-1", DateTimeOffset.UtcNow);
        order.AddItem(new OrderItem(Guid.NewGuid(), "Latte", 1, 5));
        A.CallTo(() => _repository.GetById<Order>(orderId, 2)).Returns(order);

        // Act
        await _sut.Handle(new PlaceOrder(orderId, new Customer("John Doe"), 2), CancellationToken.None);

        // Assert
        A.CallTo(() => _repository.GetById<Order>(orderId, 2)).MustHaveHappenedOnceExactly();
    }
}
