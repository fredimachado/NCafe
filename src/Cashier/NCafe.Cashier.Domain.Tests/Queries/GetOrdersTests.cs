using NCafe.Cashier.Domain.Queries;
using NCafe.Cashier.Domain.ReadModels;
using NCafe.Core.ReadModels;
using System.Threading;

namespace NCafe.Cashier.Domain.Tests.Queries;

public class GetOrdersTests
{
    private static readonly DateTimeOffset FirstPlacedAt = new(2026, 12, 3, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task ReturnsOrdersNewestPlacedFirst()
    {
        var first = new Order { PlacedAt = FirstPlacedAt };
        var second = new Order { PlacedAt = FirstPlacedAt.AddMinutes(1) };
        var third = new Order { PlacedAt = FirstPlacedAt.AddMinutes(2) };

        var result = await GetOrdersFrom([first, third, second]);

        result.ShouldBe([third, second, first]);
    }

    [Fact]
    public async Task ReturnsOnlyTheMostRecentlyPlaced()
    {
        var orders = Enumerable.Range(0, 21)
            .Select(index => new Order { PlacedAt = FirstPlacedAt.AddMinutes(index) }).ToArray();

        var result = await GetOrdersFrom(orders);

        result.Length.ShouldBe(20);
        result.ShouldNotContain(orders[0]);
    }

    // The screen's Retry refund is on the order's row, so an order that owes a refund stays listed whatever its age.
    [Theory]
    [InlineData(nameof(PaymentStatus.RefundFailed))]
    [InlineData(nameof(PaymentStatus.Paid))]
    public async Task KeepsAnOrderThatOwesARefund_BehindTwentyNewerOrders(string payment)
    {
        var owing = new Order { PlacedAt = FirstPlacedAt, Status = OrderStatus.Canceled, Payment = Enum.Parse<PaymentStatus>(payment) };
        var newer = NewerOrders(GetOrders.Limit);

        var result = await GetOrdersFrom([owing, .. newer]);

        result.ShouldBe([.. newer.Reverse(), owing]);
    }

    [Fact]
    public async Task DropsARefundedOrder_BehindTwentyNewerOrders()
    {
        var refunded = new Order { PlacedAt = FirstPlacedAt, Status = OrderStatus.Canceled, Payment = PaymentStatus.Refunded };
        var newer = NewerOrders(GetOrders.Limit);

        var result = await GetOrdersFrom([refunded, .. newer]);

        result.ShouldBe(newer.Reverse());
    }

    // An order that owes a refund and is among the newest is listed once.
    [Fact]
    public async Task ListsARecentOrderThatOwesARefundOnce()
    {
        var owing = new Order { PlacedAt = FirstPlacedAt.AddHours(1), Status = OrderStatus.Canceled, Payment = PaymentStatus.RefundFailed };
        var older = NewerOrders(GetOrders.Limit);

        var result = await GetOrdersFrom([.. older, owing]);

        result.Length.ShouldBe(GetOrders.Limit);
        result[0].ShouldBeSameAs(owing);
        result.Count(order => order == owing).ShouldBe(1);
    }

    private static Order[] NewerOrders(int count) =>
        [.. Enumerable.Range(1, count).Select(index => new Order { PlacedAt = FirstPlacedAt.AddMinutes(index) })];

    private static Task<Order[]> GetOrdersFrom(Order[] orders)
    {
        var repository = A.Fake<IReadModelRepository<Order>>();
        A.CallTo(() => repository.GetAll()).Returns(orders);
        return new GetOrdersHandler(repository).Handle(new GetOrders(), CancellationToken.None);
    }
}
