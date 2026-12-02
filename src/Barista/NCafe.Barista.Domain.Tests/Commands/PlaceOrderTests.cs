using Microsoft.Extensions.Logging.Abstractions;
using NCafe.Barista.Domain.Commands;
using NCafe.Barista.Domain.Entities;
using NCafe.Core.Exceptions;
using NCafe.Core.Repositories;
using System.Threading;

namespace NCafe.Barista.Domain.Tests.Commands;

public class PlaceOrderTests
{
    private readonly PlaceOrderHandler _sut;
    private readonly IRepository _repository;

    public PlaceOrderTests()
    {
        _repository = A.Fake<IRepository>();
        _sut = new PlaceOrderHandler(_repository, NullLogger<PlaceOrderHandler>.Instance);
    }

    [Fact]
    public async Task ShouldSaveOrder()
    {
        // Arrange
        var orderId = Guid.NewGuid();
        var productId = Guid.NewGuid();
        var orderItem = new OrderItem(productId, "Cappuccino", 1, 3.99m);
        var customer = "John Doe";
        var command = new PlaceOrder(orderId, [orderItem], customer);
        A.CallTo(() => _repository.Save(A<BaristaOrder>._)).Returns(7L);

        // Act
        var result = await _sut.Handle(command, CancellationToken.None);

        // Assert
        result.ShouldBe(new PlaceOrderResult.Placed(7));
        A.CallTo(() => _repository.Save(A<BaristaOrder>.That.Matches(o => o.Id == orderId && o.Customer == customer)))
            .MustHaveHappenedOnceExactly();
    }

    [Fact]
    public async Task ShouldReturnAlreadyPlaced_WhenOrderAlreadyStored()
    {
        var command = new PlaceOrder(Guid.NewGuid(), [new OrderItem(Guid.NewGuid(), "Cappuccino", 1, 3.99m)], "John Doe");
        A.CallTo(() => _repository.Save(A<BaristaOrder>._))
            .ThrowsAsync(new AggregateConflictException(typeof(BaristaOrder), command.Id, new Exception()));

        var result = await _sut.Handle(command, CancellationToken.None);

        result.ShouldBeOfType<PlaceOrderResult.AlreadyPlaced>();
    }

    [Fact]
    public async Task ShouldPropagateOtherFailures()
    {
        var command = new PlaceOrder(Guid.NewGuid(), [new OrderItem(Guid.NewGuid(), "Cappuccino", 1, 3.99m)], "John Doe");
        var failure = new TimeoutException();
        A.CallTo(() => _repository.Save(A<BaristaOrder>._)).ThrowsAsync(failure);

        var exception = await Should.ThrowAsync<TimeoutException>(() => _sut.Handle(command, CancellationToken.None));

        exception.ShouldBeSameAs(failure);
    }
}
