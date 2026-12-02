using Microsoft.Extensions.Time.Testing;
using NCafe.Cashier.Domain.Commands;
using NCafe.Cashier.Domain.Entities;
using NCafe.Core.Domain;
using NCafe.Core.Repositories;
using System.Threading;

namespace NCafe.Cashier.Domain.Tests.Commands;

public class CreateOrderTests
{
    private readonly CreateOrderHandler _sut;
    private readonly IRepository _repository;
    private readonly FakeTimeProvider _timeProvider;

    public CreateOrderTests()
    {
        _repository = A.Fake<IRepository>();
        _timeProvider = new FakeTimeProvider();
        _sut = new CreateOrderHandler(_repository, _timeProvider);
    }

    [Fact]
    public async Task ShouldSaveOrder()
    {
        // Arrange
        var createdAt = DateTimeOffset.UtcNow;
        _timeProvider.SetUtcNow(createdAt);
        var createdBy = "cashier-1";
        var command = new CreateOrder(createdBy);

        // Act
        await _sut.Handle(command, CancellationToken.None);

        // Assert
        A.CallTo(() => _repository.Save(A<Order>.That.Matches(o => o.Status == OrderStatus.New &&
                                                                   o.CreatedBy == createdBy &&
                                                                   o.CreatedAt == createdAt)))
            .MustHaveHappenedOnceExactly();
    }

    [Theory]
    [InlineData(0L)]
    [InlineData(5L)]
    public async Task ReturnsTheIdAndStoredVersion(long storedVersion)
    {
        // Arrange
        Guid savedId = default;
        A.CallTo(() => _repository.Save(A<Order>._))
            .ReturnsLazily((AggregateRoot order) =>
            {
                savedId = order.Id;
                return storedVersion;
            });

        // Act
        var result = await _sut.Handle(new CreateOrder("cashier-1"), CancellationToken.None);

        // Assert
        savedId.ShouldNotBe(Guid.Empty);
        result.ShouldBe(new CreatedOrder(savedId, storedVersion));
    }
}
