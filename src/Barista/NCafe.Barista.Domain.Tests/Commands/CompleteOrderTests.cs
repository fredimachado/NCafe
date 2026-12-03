using NCafe.Barista.Domain.Commands;
using NCafe.Barista.Domain.Entities;
using NCafe.Barista.Domain.Events;
using NCafe.Barista.Domain.Exceptions;
using NCafe.Core.Domain;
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
    public async Task ShouldSaveAndReturnTheCompletedRevision()
    {
        // Arrange
        var orderId = Guid.NewGuid();
        var order = new BaristaOrder(orderId, [new(Guid.NewGuid(), "Latte", 1, 4)], "John Doe");
        A.CallTo(() => _repository.GetById<BaristaOrder>(orderId, 0)).Returns(order);
        A.CallTo(() => _repository.Save(order)).Returns(3L);
        var command = new CompleteOrder(orderId, 0);

        // Act
        var result = await _sut.Handle(command, CancellationToken.None);

        // Assert
        result.ShouldBe(new CompleteOrderResult(3, Appended: true));
        order.GetPendingEvents().OfType<OrderPrepared>().ShouldHaveSingleItem().Id.ShouldBe(orderId);
        A.CallTo(() => _repository.Save(order)).MustHaveHappenedOnceExactly();
    }

    [Fact]
    public async Task AlreadyCompleted_ReturnsTheCommandVersionWithoutSaving()
    {
        var order = new BaristaOrder(Guid.NewGuid(), [new(Guid.NewGuid(), "Latte", 1, 4)], "John Doe");
        order.CompletePreparation();
        A.CallTo(() => _repository.GetById<BaristaOrder>(order.Id, 3)).Returns(order);

        var result = await _sut.Handle(new CompleteOrder(order.Id, 3), CancellationToken.None);

        A.CallTo(() => _repository.Save(A<AggregateRoot>._)).MustNotHaveHappened();
        result.ShouldBe(new CompleteOrderResult(3, Appended: false));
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
