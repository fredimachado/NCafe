using NCafe.Barista.Domain.Commands;
using NCafe.Barista.Domain.Entities;
using NCafe.Barista.Domain.Events;
using NCafe.Barista.Domain.Exceptions;
using NCafe.Core.Domain;
using NCafe.Core.Repositories;
using System.Threading;

namespace NCafe.Barista.Domain.Tests.Commands;

public class StartOrderTests
{
    private readonly StartOrderHandler _sut;
    private readonly IRepository _repository;

    public StartOrderTests()
    {
        _repository = A.Fake<IRepository>();
        _sut = new StartOrderHandler(_repository);
    }

    [Fact]
    public async Task GivenOrderNotFound_ShouldThrow()
    {
        // Arrange
        var orderId = Guid.NewGuid();
        A.CallTo(() => _repository.GetById<BaristaOrder>(orderId, 0)).Returns((BaristaOrder)null);

        // Act
        var exception = await Record.ExceptionAsync(() => _sut.Handle(new StartOrder(orderId, 0), CancellationToken.None));

        // Assert
        exception.ShouldBeOfType<OrderNotFoundException>();
    }

    [Fact]
    public async Task ShouldSaveAndReturnTheNewVersion()
    {
        // Arrange
        var orderId = Guid.NewGuid();
        var order = NewOrder(orderId);
        var before = order.GetPendingEvents().Count;
        A.CallTo(() => _repository.GetById<BaristaOrder>(orderId, 0)).Returns(order);
        Event[] appended = null;
        A.CallTo(() => _repository.Save(A<BaristaOrder>._))
            .Invokes((AggregateRoot saved) => appended = saved.GetPendingEvents().Skip(before).ToArray())
            .Returns(5L);

        // Act
        var result = await _sut.Handle(new StartOrder(orderId, 0), CancellationToken.None);

        // Assert
        result.ShouldBe(new OrderVersion(5));
        appended.ShouldNotBeNull().ShouldHaveSingleItem().ShouldBeOfType<OrderPreparationStarted>().Id.ShouldBe(orderId);
    }

    [Fact]
    public async Task LoadsAtTheCommandVersion()
    {
        // Arrange
        var orderId = Guid.NewGuid();
        A.CallTo(() => _repository.GetById<BaristaOrder>(orderId, 2)).Returns(NewOrder(orderId));

        // Act
        await _sut.Handle(new StartOrder(orderId, 2), CancellationToken.None);

        // Assert
        A.CallTo(() => _repository.GetById<BaristaOrder>(orderId, 2)).MustHaveHappenedOnceExactly();
    }

    [Fact]
    public async Task AlreadyStarted_ReturnsTheCommandVersionWithoutSaving()
    {
        // Arrange: the fixture's start is still pending, so "nothing new" must not mean "nothing pending".
        var orderId = Guid.NewGuid();
        var order = NewOrder(orderId);
        order.StartPreparation();
        A.CallTo(() => _repository.GetById<BaristaOrder>(orderId, 3)).Returns(order);

        // Act
        var result = await _sut.Handle(new StartOrder(orderId, 3), CancellationToken.None);

        // Assert
        result.ShouldBe(new OrderVersion(3));
        A.CallTo(() => _repository.Save(A<AggregateRoot>._)).MustNotHaveHappened();
    }

    private static BaristaOrder NewOrder(Guid id) => new(id, [new(Guid.NewGuid(), "Latte", 1, 4)], "John Doe");
}
