using NCafe.Barista.Domain.Commands;
using NCafe.Barista.Domain.Entities;
using NCafe.Barista.Domain.Exceptions;
using NCafe.Core.Repositories;
using System.Threading;

namespace NCafe.Barista.Domain.Tests.Commands;

public class CompleteOrderTests
{
    private readonly CompleteOrderHandler _sut;
    private readonly IRepository _repository;

    public CompleteOrderTests()
    {
        _repository = A.Fake<IRepository>();
        _sut = new CompleteOrderHandler(_repository);
    }

    [Fact]
    public async Task GivenOrderNotFound_ShouldThrowException()
    {
        // Arrange
        var orderId = Guid.NewGuid();
        A.CallTo(() => _repository.GetById<BaristaOrder>(orderId, 0))
            .Returns((BaristaOrder)null);

        var command = new CompleteOrder(orderId, 0);

        // Act
        var exception = await Record.ExceptionAsync(() => _sut.Handle(command, CancellationToken.None));

        // Assert
        exception.ShouldBeOfType<OrderNotFoundException>();
    }

    [Fact]
    public async Task ShouldSaveOrder()
    {
        // Arrange
        var orderId = Guid.NewGuid();
        A.CallTo(() => _repository.GetById<BaristaOrder>(orderId, 0))
            .Returns(new BaristaOrder(orderId, [new(Guid.NewGuid(), "Latte", 1, 4)], "John Doe"));
        var command = new CompleteOrder(orderId, 0);

        // Act
        await _sut.Handle(command, CancellationToken.None);

        // Assert
        A.CallTo(() => _repository.Save(A<BaristaOrder>.That.Matches(o => o.Id == orderId && o.IsCompleted == true)))
            .MustHaveHappenedOnceExactly();
    }

    [Fact]
    public async Task LoadsAtTheCommandVersion()
    {
        // Arrange
        var orderId = Guid.NewGuid();
        A.CallTo(() => _repository.GetById<BaristaOrder>(orderId, 2))
            .Returns(new BaristaOrder(orderId, [new(Guid.NewGuid(), "Latte", 1, 4)], "John Doe"));

        // Act
        await _sut.Handle(new CompleteOrder(orderId, 2), CancellationToken.None);

        // Assert
        A.CallTo(() => _repository.GetById<BaristaOrder>(orderId, 2)).MustHaveHappenedOnceExactly();
    }
}
