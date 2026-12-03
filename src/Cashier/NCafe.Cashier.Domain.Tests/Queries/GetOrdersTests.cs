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

    private static Task<Order[]> GetOrdersFrom(Order[] orders)
    {
        var repository = A.Fake<IReadModelRepository<Order>>();
        A.CallTo(() => repository.GetAll()).Returns(orders);
        return new GetOrdersHandler(repository).Handle(new GetOrders(), CancellationToken.None);
    }
}
