using NCafe.Cashier.Domain.Payments;
using NCafe.Cashier.Domain.Projections;
using NCafe.Cashier.Domain.Queries;
using NCafe.Cashier.Domain.ReadModels;
using NCafe.Cashier.Domain.Tests.Projections;
using NCafe.Cashier.Domain.ValueObjects;
using NCafe.Core.ReadModels;
using System.Threading;
using OrderEntity = NCafe.Cashier.Domain.Entities.Order;

namespace NCafe.Cashier.Domain.Tests.Queries;

public class GetReadyOrdersTests
{
    private static readonly DateTimeOffset PlacedAt = new(2026, 12, 3, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task ReturnsOnlyOrdersCompletedAndPaid()
    {
        var ready = ReadyOrder(PlacedAt, PlacedAt.AddMinutes(3));
        ready.PaidAt = PlacedAt.AddMinutes(2);
        var result = await GetReadyOrdersFrom(
        [
            new Order { Status = OrderStatus.Placed, Payment = PaymentStatus.Paid, PaidAt = PlacedAt },
            new Order { Status = OrderStatus.Preparing, Payment = PaymentStatus.Paid, PaidAt = PlacedAt },
            ready,
            new Order { Status = OrderStatus.Completed, Payment = PaymentStatus.Unpaid, CompletedAt = PlacedAt.AddMinutes(1) },
            new Order { Status = OrderStatus.Completed, Payment = PaymentStatus.Declined, CompletedAt = PlacedAt.AddMinutes(2) },
            new Order { Status = OrderStatus.HandedOver, Payment = PaymentStatus.Paid, PaidAt = PlacedAt, CompletedAt = PlacedAt.AddMinutes(1) },
        ]);

        result.ShouldBe([ready]);
    }

    [Fact]
    public async Task ReturnsOldestReadyFirst()
    {
        var firstReady = ReadyOrder(PlacedAt.AddMinutes(2), PlacedAt.AddMinutes(3));
        var secondReady = ReadyOrder(PlacedAt, PlacedAt.AddMinutes(4));
        var thirdReady = ReadyOrder(PlacedAt.AddMinutes(1), PlacedAt.AddMinutes(4));

        var result = await GetReadyOrdersFrom([thirdReady, firstReady, secondReady]);

        result.ShouldBe([firstReady, secondReady, thirdReady]);
    }

    [Fact]
    public async Task ReturnsOldestReadyFirst_ByTheLaterOfCompletionAndPayment()
    {
        var paidLast = ReadyOrder(PlacedAt, PlacedAt.AddMinutes(1));
        paidLast.PaidAt = PlacedAt.AddMinutes(5);
        var completedLast = ReadyOrder(PlacedAt, PlacedAt.AddMinutes(3));
        completedLast.PaidAt = PlacedAt.AddMinutes(2);

        var result = await GetReadyOrdersFrom([paidLast, completedLast]);

        result.ShouldBe([completedLast, paidLast]);
    }

    [Fact]
    public async Task ReturnsEveryReadyOrder()
    {
        var orders = Enumerable.Range(0, 25)
            .Select(index => ReadyOrder(PlacedAt, PlacedAt.AddMinutes(index + 1))).ToArray();

        var result = await GetReadyOrdersFrom(orders);

        result.ShouldBe(orders);
    }

    // C-I5a. Pickup's list comes from the view, so the order leaves it once the cancel is projected.
    [Fact]
    public async Task CancelingAReadyOrder_TakesItOffTheReadyList()
    {
        var projection = new ProjectionReplay<Order>();
        OrderProjection.Register(projection);
        var order = new OrderEntity(Guid.NewGuid(), "cashier-1", PlacedAt.AddMinutes(-1));
        order.AddItem(new OrderItem(Guid.NewGuid(), "Latte", 1, 4m));
        order.PlaceOrder(new Customer("Ana"), PlacedAt);
        order.Complete(PlacedAt.AddMinutes(1), remake: 0);
        var requested = order.RequestCharge(new PaymentToken("tok_approve"), PlacedAt.AddMinutes(2));
        order.RecordPayment(requested.Charge, new PaymentResult.Approved("ref-1"), PlacedAt.AddMinutes(2));
        projection.Apply(order.GetPendingEvents());
        (await GetReadyOrdersFrom([.. projection.Models.Values])).ShouldHaveSingleItem().Id.ShouldBe(order.Id);

        order.Cancel(PlacedAt.AddMinutes(3));
        projection.Apply(order.GetPendingEvents().TakeLast(1));

        (await GetReadyOrdersFrom([.. projection.Models.Values])).ShouldBeEmpty();
    }

    [Fact]
    public async Task ARemadeOrder_LeavesTheReadyListUntilItIsCompletedAgain()
    {
        var projection = new ProjectionReplay<Order>();
        OrderProjection.Register(projection);
        var order = new OrderEntity(Guid.NewGuid(), "cashier-1", PlacedAt.AddMinutes(-1));
        order.AddItem(new OrderItem(Guid.NewGuid(), "Latte", 1, 4m));
        order.PlaceOrder(new Customer("Ana"), PlacedAt);
        order.Complete(PlacedAt.AddMinutes(1), remake: 0);
        var requested = order.RequestCharge(new PaymentToken("tok_approve"), PlacedAt.AddMinutes(2));
        order.RecordPayment(requested.Charge, new PaymentResult.Approved("ref-1"), PlacedAt.AddMinutes(2));
        projection.Apply(order.GetPendingEvents());
        (await GetReadyOrdersFrom([.. projection.Models.Values])).ShouldHaveSingleItem().Id.ShouldBe(order.Id);

        order.RequestRemake(PlacedAt.AddMinutes(3));
        projection.Apply(order.GetPendingEvents().TakeLast(1));
        (await GetReadyOrdersFrom([.. projection.Models.Values])).ShouldBeEmpty();

        order.Complete(PlacedAt.AddMinutes(5), remake: 1);
        projection.Apply(order.GetPendingEvents().TakeLast(1));
        (await GetReadyOrdersFrom([.. projection.Models.Values])).ShouldHaveSingleItem().Id.ShouldBe(order.Id);
    }

    private static Order ReadyOrder(DateTimeOffset placedAt, DateTimeOffset completedAt) =>
        new()
        {
            Status = OrderStatus.Completed,
            Payment = PaymentStatus.Paid,
            PlacedAt = placedAt,
            CompletedAt = completedAt,
            PaidAt = placedAt,
        };

    private static Task<Order[]> GetReadyOrdersFrom(Order[] orders)
    {
        var repository = A.Fake<IReadModelRepository<Order>>();
        A.CallTo(() => repository.GetAll()).Returns(orders);
        return new GetReadyOrdersHandler(repository).Handle(new GetReadyOrders(), CancellationToken.None);
    }
}
