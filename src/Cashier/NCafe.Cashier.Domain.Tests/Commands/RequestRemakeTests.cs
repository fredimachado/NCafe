using Microsoft.Extensions.Time.Testing;
using NCafe.Cashier.Domain.Commands;
using NCafe.Cashier.Domain.Entities;
using NCafe.Cashier.Domain.Events;
using NCafe.Cashier.Domain.Exceptions;
using NCafe.Cashier.Domain.ValueObjects;
using NCafe.Core.Domain;
using NCafe.Core.Exceptions;
using NCafe.Core.Repositories;
using System.Threading;

namespace NCafe.Cashier.Domain.Tests.Commands;

public class RequestRemakeTests
{
    private readonly IRepository _repository = A.Fake<IRepository>();
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 12, 3, 10, 10, 0, TimeSpan.Zero));
    private readonly RequestRemakeHandler _handler;
    private const long Version = 12;

    public RequestRemakeTests() => _handler = new RequestRemakeHandler(_repository, _clock);

    [Fact]
    public async Task Remake_CompletedOrder_SavesTheRequestAtTheClockTimeAndReturnsTheNewVersionAndRemake()
    {
        var order = CompletedOrder();
        var before = order.GetPendingEvents().Count;
        A.CallTo(() => _repository.GetById<Order>(order.Id, Version)).Returns(order);
        Event[] appended = null;
        A.CallTo(() => _repository.Save(order))
            .Invokes((AggregateRoot saved) => appended = saved.GetPendingEvents().Skip(before).ToArray())
            .Returns(Version + 1);

        var outcome = await _handler.Handle(new RequestRemake(order.Id, Version), CancellationToken.None);

        outcome.ShouldBe(new RemakeOutcome(Version + 1, 1));
        var remade = appended.ShouldNotBeNull().ShouldHaveSingleItem().ShouldBeOfType<OrderRemakeRequested>();
        remade.RequestedAt.ShouldBe(_clock.GetUtcNow());
        remade.Remake.ShouldBe(1);
    }

    [Fact]
    public async Task Remake_UnknownOrder_ThrowsOrderNotFound()
    {
        var id = Guid.NewGuid();
        A.CallTo(() => _repository.GetById<Order>(id, Version)).Returns((Order)null);

        var exception = await Should.ThrowAsync<OrderNotFoundException>(
            () => _handler.Handle(new RequestRemake(id, Version), CancellationToken.None));

        exception.OrderId.ShouldBe(id);
        A.CallTo(() => _repository.Save(A<Order>._)).MustNotHaveHappened();
    }

    [Fact]
    public async Task Remake_PlacedOrder_ThrowsCannotRemakeAndDoesNotSave()
    {
        var order = PlacedOrder();
        A.CallTo(() => _repository.GetById<Order>(order.Id, Version)).Returns(order);

        var exception = await Should.ThrowAsync<CannotRemakeOrderException>(
            () => _handler.Handle(new RequestRemake(order.Id, Version), CancellationToken.None));

        exception.OrderId.ShouldBe(order.Id);
        A.CallTo(() => _repository.Save(A<Order>._)).MustNotHaveHappened();
    }

    [Fact]
    public async Task Remake_ChangedBySomeoneElse_PropagatesTheConflict()
    {
        var id = Guid.NewGuid();
        var conflict = new AggregateConflictException(typeof(Order), id);
        A.CallTo(() => _repository.GetById<Order>(id, Version)).ThrowsAsync(conflict);

        var thrown = await Should.ThrowAsync<AggregateConflictException>(
            () => _handler.Handle(new RequestRemake(id, Version), CancellationToken.None));

        thrown.ShouldBeSameAs(conflict);
        A.CallTo(() => _repository.Save(A<Order>._)).MustNotHaveHappened();
    }

    private Order PlacedOrder()
    {
        var order = new Order(Guid.NewGuid(), "cashier-1", _clock.GetUtcNow().AddMinutes(-5));
        order.AddItem(new OrderItem(Guid.NewGuid(), "Latte", 1, 4m));
        order.PlaceOrder(new Customer("Ana"), _clock.GetUtcNow().AddMinutes(-4));
        return order;
    }

    private Order CompletedOrder()
    {
        var order = PlacedOrder();
        order.Complete(_clock.GetUtcNow().AddMinutes(-1), remake: 0);
        return order;
    }
}
