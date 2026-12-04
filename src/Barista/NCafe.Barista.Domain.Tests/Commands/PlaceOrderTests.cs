using Microsoft.Extensions.Logging.Abstractions;
using NCafe.Barista.Domain.Commands;
using NCafe.Barista.Domain.Entities;
using NCafe.Core.Exceptions;
using NCafe.Core.Repositories;
using System.Threading;

namespace NCafe.Barista.Domain.Tests.Commands;

public class PlaceOrderTests
{
    private readonly PlaceOrderHandler _sut;
    private readonly IRepository _repository;

    public PlaceOrderTests()
    {
        _repository = A.Fake<IRepository>();
        _sut = new PlaceOrderHandler(_repository, NullLogger<PlaceOrderHandler>.Instance);
    }

    [Fact]
    public async Task ShouldSaveOrder()
    {
        // Arrange
        var orderId = Guid.NewGuid();
        var productId = Guid.NewGuid();
        var orderItem = new OrderItem(productId, "Cappuccino", 1, 3.99m);
        var customer = "John Doe";
        var command = new PlaceOrder(orderId, [orderItem], customer);
        A.CallTo(() => _repository.Save(A<BaristaOrder>._)).Returns(7L);

        // Act
        var result = await _sut.Handle(command, CancellationToken.None);

        // Assert
        result.ShouldBeOfType<PlaceOrderResult.Placed>().Ticket.Version.ShouldBe(7);
        A.CallTo(() => _repository.Save(A<BaristaOrder>.That.Matches(o => o.Id == orderId && o.Customer == customer)))
            .MustHaveHappenedOnceExactly();
    }

    // The consumer dead-letters an ArgumentException at once; a NullReferenceException would be retried as transient.
    // Null and empty fail the same way.
    [Theory]
    [InlineData(null)]
    [InlineData(0)]
    public async Task WithoutOrderItems_ThrowsArgumentException_AndSavesNothing(int? count)
    {
        OrderItem[] items = count is null ? null : [];
        var command = new PlaceOrder(Guid.NewGuid(), items, "John Doe");

        var exception = await Record.ExceptionAsync(() => _sut.Handle(command, CancellationToken.None));

        exception.ShouldBeAssignableTo<ArgumentException>();
        A.CallTo(() => _repository.Save(A<BaristaOrder>._)).MustNotHaveHappened();
    }

    [Fact]
    public async Task FirstDelivery_ReturnsTheTicketAtRevisionZeroWithTheStoredPlacementTime()
    {
        var item = new OrderItem(Guid.NewGuid(), "Cappuccino", 1, 3.99m);
        var command = new PlaceOrder(Guid.NewGuid(), [item], "John Doe");
        var repository = new InMemoryRepository();
        var handler = new PlaceOrderHandler(repository, NullLogger<PlaceOrderHandler>.Instance);

        var result = await handler.Handle(command, CancellationToken.None);

        var stored = await repository.GetLatest<BaristaOrder>(command.Id);
        var ticket = result.ShouldBeOfType<PlaceOrderResult.Placed>().Ticket;
        ticket.Id.ShouldBe(command.Id);
        ticket.Version.ShouldBe(0);
        ticket.Remake.ShouldBe(0);
        ticket.Customer.ShouldBe(command.Customer);
        ticket.Items.ShouldBe([new Domain.ValueObjects.OrderItem(item.ProductId, item.Name, item.Quantity, item.Price)]);
        ticket.OrderPlacedAt.ShouldBe(stored.OrderPlacedAt.Value);
        ticket.PreparationStartedAt.ShouldBeNull();
    }

    [Theory]
    [InlineData("untouched", 0, 0, false)]
    [InlineData("started", 1, 0, true)]
    [InlineData("completed", null, 0, false)]
    [InlineData("canceled", null, 0, false)]
    [InlineData("canceled before placement", null, 0, false)]
    [InlineData("remade", 3, 1, false)]
    [InlineData("remade and started", 4, 1, true)]
    public async Task Redelivery_AnnouncesTheCurrentTicketWhileTheOrderIsOpen(string state, int? revision, int remake, bool started)
    {
        var command = new PlaceOrder(Guid.NewGuid(), [new OrderItem(Guid.NewGuid(), "Cappuccino", 1, 3.99m)], "John Doe");
        var repository = new InMemoryRepository();
        var handler = new PlaceOrderHandler(repository, NullLogger<PlaceOrderHandler>.Instance);
        if (state == "canceled before placement")
        {
            await repository.Save(BaristaOrder.CanceledBeforePlaced(command.Id, DateTimeOffset.UnixEpoch));
        }
        else
        {
            (await handler.Handle(command, CancellationToken.None)).ShouldBeOfType<PlaceOrderResult.Placed>();
        }

        var stored = await repository.GetLatest<BaristaOrder>(command.Id);
        if (state is "started" or "completed" or "remade" or "remade and started")
        {
            stored.StartPreparation();
        }

        if (state is "completed" or "remade" or "remade and started")
        {
            stored.CompletePreparation();
        }

        if (remake > 0)
        {
            stored.RequestRemake(remake, DateTimeOffset.UnixEpoch);
        }

        if (state == "remade and started")
        {
            stored.StartPreparation();
        }

        if (state == "canceled")
        {
            stored.Cancel(DateTimeOffset.UnixEpoch);
        }

        await repository.Save(stored);
        var events = stored.GetPendingEvents().ToArray();
        var result = await handler.Handle(command with { Customer = "A different name" }, CancellationToken.None);

        if (revision is not null)
        {
            var ticket = result.ShouldBeOfType<PlaceOrderResult.Placed>().Ticket;
            ticket.Id.ShouldBe(command.Id);
            ticket.Version.ShouldBe(revision.Value);
            ticket.Remake.ShouldBe(remake);
            ticket.Customer.ShouldBe(command.Customer);
            ticket.Items.ShouldBe(stored.Items);
            ticket.OrderPlacedAt.ShouldBe(stored.OrderPlacedAt.Value);
            ticket.PreparationStartedAt.ShouldBe(stored.PreparationStartedAt);
            (ticket.PreparationStartedAt is not null).ShouldBe(started);
        }
        else
        {
            result.ShouldBeOfType<PlaceOrderResult.Ignored>();
        }

        var afterRedelivery = await repository.GetLatest<BaristaOrder>(command.Id);
        afterRedelivery.GetPendingEvents().ShouldBe(events);
    }

    [Fact]
    public async Task ShouldPropagateOtherFailures()
    {
        var command = new PlaceOrder(Guid.NewGuid(), [new OrderItem(Guid.NewGuid(), "Cappuccino", 1, 3.99m)], "John Doe");
        var failure = new TimeoutException();
        A.CallTo(() => _repository.Save(A<BaristaOrder>._)).ThrowsAsync(failure);

        var exception = await Should.ThrowAsync<TimeoutException>(() => _sut.Handle(command, CancellationToken.None));

        exception.ShouldBeSameAs(failure);
    }
}
