using Microsoft.Extensions.Time.Testing;
using NCafe.Cashier.Domain.Commands;
using NCafe.Cashier.Domain.Entities;
using NCafe.Cashier.Domain.Events;
using NCafe.Cashier.Domain.Exceptions;
using NCafe.Cashier.Domain.Payments;
using NCafe.Cashier.Domain.ValueObjects;
using NCafe.Core.Repositories;
using System.Threading;

namespace NCafe.Cashier.Domain.Tests.Commands;

public class HandOverOrderTests
{
    private readonly IRepository _repository = A.Fake<IRepository>();
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 12, 3, 10, 5, 0, TimeSpan.Zero));
    private readonly HandOverOrderHandler _handler;
    private const long Version = 12;

    public HandOverOrderTests() => _handler = new HandOverOrderHandler(_repository, _clock);

    [Fact]
    public async Task HandOver_CompletedOrder_SavesItHandedOverAtTheClockTime()
    {
        var order = PreparingOrder();
        order.Complete(_clock.GetUtcNow().AddMinutes(-1), remake: 0);
        Pay(order);

        await _handler.Handle(new HandOverOrder(order.Id, Version), CancellationToken.None);

        A.CallTo(() => _repository.Save(A<Order>.That.Matches(o => o.Id == order.Id && o.Status == OrderStatus.HandedOver)))
            .MustHaveHappenedOnceExactly();
        order.GetPendingEvents().Last().ShouldBeOfType<OrderHandedOver>().HandedOverAt.ShouldBe(_clock.GetUtcNow());
    }

    [Fact]
    public async Task HandOver_UnknownOrder_ThrowsOrderNotFound()
    {
        var id = Guid.NewGuid();
        A.CallTo(() => _repository.GetById<Order>(id, Version)).Returns((Order)null);

        var exception = await Should.ThrowAsync<OrderNotFoundException>(
            () => _handler.Handle(new HandOverOrder(id, Version), CancellationToken.None));

        exception.OrderId.ShouldBe(id);
        A.CallTo(() => _repository.Save(A<Order>._)).MustNotHaveHappened();
    }

    [Fact]
    public async Task HandOver_OrderNotReady_ThrowsAndDoesNotSave()
    {
        var order = PreparingOrder();

        await Should.ThrowAsync<CannotHandOverOrderException>(
            () => _handler.Handle(new HandOverOrder(order.Id, Version), CancellationToken.None));

        A.CallTo(() => _repository.Save(A<Order>._)).MustNotHaveHappened();
    }

    [Fact]
    public async Task HandOver_AlreadyHandedOver_DoesNotSave()
    {
        var order = PreparingOrder();
        order.Complete(_clock.GetUtcNow().AddMinutes(-2), remake: 0);
        Pay(order);
        order.HandOver(_clock.GetUtcNow().AddMinutes(-1));

        await _handler.Handle(new HandOverOrder(order.Id, Version), CancellationToken.None);

        A.CallTo(() => _repository.GetById<Order>(order.Id, Version)).MustHaveHappenedOnceExactly();
        A.CallTo(() => _repository.Save(A<Order>._)).MustNotHaveHappened();
    }

    private void Pay(Order order) =>
        order.RecordPayment(
            order.RequestCharge(new PaymentToken("tok_approve"), _clock.GetUtcNow().AddMinutes(-3)).Charge,
            new PaymentResult.Approved("ref-1"), _clock.GetUtcNow().AddMinutes(-3));

    private Order PreparingOrder()
    {
        var now = _clock.GetUtcNow();
        var order = new Order(Guid.NewGuid(), "cashier-1", now.AddMinutes(-5));
        order.AddItem(new OrderItem(Guid.NewGuid(), "Latte", 1, 4m));
        order.PlaceOrder(new Customer("Ana"), now.AddMinutes(-4));
        order.StartPreparation(now.AddMinutes(-3), remake: 0);
        A.CallTo(() => _repository.GetById<Order>(order.Id, Version)).Returns(order);
        return order;
    }
}
