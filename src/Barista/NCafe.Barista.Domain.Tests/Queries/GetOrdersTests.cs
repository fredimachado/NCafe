using NCafe.Barista.Domain.Queries;
using NCafe.Barista.Domain.ReadModels;
using NCafe.Core.ReadModels;
using System.Threading;

namespace NCafe.Barista.Domain.Tests.Queries;

public class GetOrdersTests
{
    private readonly GetOrdersHandler _sut;
    private readonly IReadModelRepository<BaristaOrder> _orderRepository;

    public GetOrdersTests()
    {
        _orderRepository = A.Fake<IReadModelRepository<BaristaOrder>>();
        _sut = new GetOrdersHandler(_orderRepository);
    }

    [Fact]
    public async Task ShouldReturnOpenOrdersOldestFirst()
    {
        // Arrange
        var now = DateTimeOffset.UtcNow;
        var completed = new BaristaOrder { Id = Guid.NewGuid(), CustomerName = "Ann", OrderPlacedAt = now.AddMinutes(-10), IsCompleted = true };
        var newer = new BaristaOrder { Id = Guid.NewGuid(), CustomerName = "Bob", OrderPlacedAt = now.AddMinutes(-1) };
        var older = new BaristaOrder { Id = Guid.NewGuid(), CustomerName = "Cid", OrderPlacedAt = now.AddMinutes(-5) };

        A.CallTo(() => _orderRepository.GetAll())
            .Returns(new[] { completed, newer, older });

        // Act
        var result = await _sut.Handle(new GetOrders(), CancellationToken.None);

        // Assert
        result.ShouldBe([older, newer]);
    }

    [Fact]
    public async Task ShouldNotReturnCanceledOrders()
    {
        var open = new BaristaOrder { Id = Guid.NewGuid(), CustomerName = "Ann" };
        var canceled = new BaristaOrder { Id = Guid.NewGuid(), CustomerName = "Bob", IsCanceled = true };
        A.CallTo(() => _orderRepository.GetAll()).Returns(new[] { open, canceled });

        var result = await _sut.Handle(new GetOrders(), CancellationToken.None);

        result.ShouldBe([open]);
    }
}
