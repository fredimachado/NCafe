using NCafe.Cashier.Domain.Queries;
using NCafe.Cashier.Domain.ReadModels;
using NCafe.Core.ReadModels;
using System.Threading;

namespace NCafe.Cashier.Domain.Tests.Queries;

public class GetReadyOrdersTests
{
    private static readonly DateTimeOffset PlacedAt = new(2026, 12, 3, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task ReturnsOnlyOrdersReadyForPickup()
    {
        var ready = new Order { Status = OrderStatus.Completed, CompletedAt = PlacedAt.AddMinutes(3) };
        var result = await GetReadyOrdersFrom(
        [
            new Order { Status = OrderStatus.Placed },
            new Order { Status = OrderStatus.Preparing },
            ready,
            new Order { Status = OrderStatus.HandedOver, CompletedAt = PlacedAt.AddMinutes(1) },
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
    public async Task ReturnsEveryReadyOrder()
    {
        var orders = Enumerable.Range(0, 25)
            .Select(index => ReadyOrder(PlacedAt, PlacedAt.AddMinutes(index + 1))).ToArray();

        var result = await GetReadyOrdersFrom(orders);

        result.ShouldBe(orders);
    }

    private static Order ReadyOrder(DateTimeOffset placedAt, DateTimeOffset completedAt) =>
        new() { Status = OrderStatus.Completed, PlacedAt = placedAt, CompletedAt = completedAt };

    private static Task<Order[]> GetReadyOrdersFrom(Order[] orders)
    {
        var repository = A.Fake<IReadModelRepository<Order>>();
        A.CallTo(() => repository.GetAll()).Returns(orders);
        return new GetReadyOrdersHandler(repository).Handle(new GetReadyOrders(), CancellationToken.None);
    }
}
