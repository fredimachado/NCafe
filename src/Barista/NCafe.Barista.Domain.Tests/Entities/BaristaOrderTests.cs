using NCafe.Barista.Domain.Entities;
using NCafe.Barista.Domain.Events;
using NCafe.Barista.Domain.Exceptions;

namespace NCafe.Barista.Domain.Tests.Entities;

public class BaristaOrderTests
{
    [Fact]
    public void GivenOrderCreated_ShouldHaveAppliedOrderPlacedEvent()
    {
        // Arrange
        var id = Guid.NewGuid();
        var productId = Guid.NewGuid();
        var productName = "Latte";
        var quantity = 1;
        var price = 4.5m;

        // Act
        var baristaOrder = new BaristaOrder(id, [new(productId, productName, quantity, price)], "John Doe");

        // Assert
        var @event = baristaOrder.GetPendingEvents().ShouldHaveSingleItem();
        @event.ShouldBeOfType<OrderPlaced>();

        baristaOrder.Id.ShouldBe(id);
        baristaOrder.Items.Count.ShouldBe(1);
        var item = baristaOrder.Items.First();
        item.ProductId.ShouldBe(productId);
        item.Name.ShouldBe(productName);
        item.Quantity.ShouldBe(quantity);
        item.Price.ShouldBe(price);
        baristaOrder.Customer.ShouldBe("John Doe");
    }

    [Fact]
    public void GivenOrderCompleted_ShouldHaveAppliedOrderPreparedEvent()
    {
        // Arrange
        var id = Guid.NewGuid();
        var baristaOrder = new BaristaOrder(id, [new(Guid.NewGuid(), "Latte", 1, 4)], "John Doe");

        // Act
        baristaOrder.CompletePreparation();

        // Assert
        var @event = baristaOrder.GetPendingEvents().Last();
        @event.ShouldBeOfType<OrderPrepared>();

        baristaOrder.IsCompleted.ShouldBeTrue();
    }

    [Fact]
    public void StartPreparation_RaisesOrderPreparationStarted()
    {
        // Arrange
        var baristaOrder = NewOrder();

        // Act
        baristaOrder.StartPreparation();

        // Assert
        var @event = baristaOrder.GetPendingEvents().Last().ShouldBeOfType<OrderPreparationStarted>();
        @event.Id.ShouldBe(baristaOrder.Id);
        baristaOrder.PreparationStartedAt.ShouldBe(@event.PreparationStartedAt);
        baristaOrder.IsCompleted.ShouldBeFalse();
    }

    [Fact]
    public void StartPreparation_Twice_RaisesOnce()
    {
        // Arrange
        var baristaOrder = NewOrder();
        baristaOrder.StartPreparation();
        var startedAt = baristaOrder.PreparationStartedAt;

        // Act
        baristaOrder.StartPreparation();

        // Assert
        baristaOrder.GetPendingEvents().OfType<OrderPreparationStarted>().ShouldHaveSingleItem();
        baristaOrder.PreparationStartedAt.ShouldBe(startedAt);
    }

    [Fact]
    public void StartPreparation_WhenCompleted_Throws()
    {
        // Arrange
        var baristaOrder = NewOrder();
        baristaOrder.CompletePreparation();
        var before = baristaOrder.GetPendingEvents().Count;

        // Act
        var exception = Should.Throw<CannotStartPreparationException>(() => baristaOrder.StartPreparation());

        // Assert
        exception.OrderId.ShouldBe(baristaOrder.Id);
        exception.Message.ShouldBe($"Cannot start preparing order '{baristaOrder.Id}' when it is completed.");
        baristaOrder.GetPendingEvents().Count.ShouldBe(before);
        baristaOrder.PreparationStartedAt.ShouldBeNull();
    }

    [Fact]
    public void CompletePreparation_WhenStarted_Completes()
    {
        // Arrange
        var baristaOrder = NewOrder();
        baristaOrder.StartPreparation();

        // Act
        baristaOrder.CompletePreparation();

        // Assert
        baristaOrder.GetPendingEvents().Last().ShouldBeOfType<OrderPrepared>();
        baristaOrder.IsCompleted.ShouldBeTrue();
    }

    [Fact]
    public void Cancel_OpenOrder_RaisesOrderCanceled()
    {
        var order = NewOrder();
        var canceledAt = DateTimeOffset.UnixEpoch;

        order.Cancel(canceledAt);

        var canceled = order.GetPendingEvents().Last().ShouldBeOfType<OrderCanceled>();
        canceled.Id.ShouldBe(order.Id);
        canceled.CanceledAt.ShouldBe(canceledAt);
        order.IsCanceled.ShouldBeTrue();
        order.CanceledAt.ShouldBe(canceledAt);
    }

    [Fact]
    public void Cancel_CompletedOrder_RecordsTheCancelAndStaysCompleted()
    {
        var order = NewOrder();
        order.CompletePreparation();
        var preparedAt = order.OrderPreparedAt;
        var canceledAt = DateTimeOffset.UnixEpoch;

        order.Cancel(canceledAt);

        order.GetPendingEvents().Last().ShouldBeOfType<OrderCanceled>().CanceledAt.ShouldBe(canceledAt);
        order.IsCanceled.ShouldBeTrue();
        order.IsCompleted.ShouldBeTrue();
        order.OrderPreparedAt.ShouldBe(preparedAt);
    }

    [Fact]
    public void CanceledBeforePlaced_StartsACanceledStream()
    {
        var id = Guid.NewGuid();
        var canceledAt = DateTimeOffset.UnixEpoch;

        var order = BaristaOrder.CanceledBeforePlaced(id, canceledAt);

        var canceled = order.GetPendingEvents().ShouldHaveSingleItem().ShouldBeOfType<OrderCanceledBeforePlaced>();
        canceled.Version.ShouldBe(0);
        canceled.Id.ShouldBe(id);
        canceled.CanceledAt.ShouldBe(canceledAt);
        order.Id.ShouldBe(id);
        order.IsCanceled.ShouldBeTrue();
        order.CanceledAt.ShouldBe(canceledAt);
        order.OrderPlacedAt.ShouldBeNull();
    }

    [Theory]
    [InlineData('S', false, false)]
    [InlineData('C', false, false)]
    [InlineData('S', true, false)]
    [InlineData('C', true, false)]
    [InlineData('S', true, true)]
    [InlineData('C', true, true)]
    public void StartOrComplete_AfterCancel_ThrowsAndRaisesNothing(char action, bool started, bool completed)
    {
        var order = NewOrder();
        if (started)
        {
            order.StartPreparation();
        }

        if (completed)
        {
            order.CompletePreparation();
        }

        order.Cancel(DateTimeOffset.UnixEpoch);
        var pendingBefore = order.GetPendingEvents().Count;
        Action prepare = action == 'S' ? order.StartPreparation : order.CompletePreparation;

        var exception = Should.Throw<CannotPrepareCanceledOrderException>(prepare);

        exception.OrderId.ShouldBe(order.Id);
        order.GetPendingEvents().Count.ShouldBe(pendingBefore);
    }

    [Fact]
    public void RequestRemake_OnACompletedOrder_ReopensItUnstartedAtThatRemake()
    {
        var order = NewOrder();
        order.StartPreparation();
        order.CompletePreparation();
        var requestedAt = DateTimeOffset.Parse("2026-12-03T10:10:00+00:00");

        order.RequestRemake(1, requestedAt);

        var remade = order.GetPendingEvents().OfType<OrderRemakeRequested>().ShouldHaveSingleItem();
        order.GetPendingEvents().Last().ShouldBeSameAs(remade);
        remade.Id.ShouldBe(order.Id);
        remade.Remake.ShouldBe(1);
        remade.RequestedAt.ShouldBe(requestedAt);
        order.IsCompleted.ShouldBeFalse();
        order.PreparationStartedAt.ShouldBeNull();
        order.OrderPreparedAt.ShouldBeNull();
        order.Remake.ShouldBe(1);
        order.Version.ShouldBe(remade.Version);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(2, 1)]
    public void RequestRemake_SameOrOlderRemake_RaisesNothing(int first, int second)
    {
        var order = NewOrder();
        order.CompletePreparation();
        order.RequestRemake(first, DateTimeOffset.UnixEpoch);
        order.CompletePreparation();
        var pendingBefore = order.GetPendingEvents().Count;

        order.RequestRemake(second, DateTimeOffset.UnixEpoch.AddMinutes(1));

        order.GetPendingEvents().Count.ShouldBe(pendingBefore);
        order.Remake.ShouldBe(first);
        order.IsCompleted.ShouldBeTrue();
    }

    [Fact]
    public void RequestRemake_OnACanceledOrder_RaisesNothing()
    {
        var order = NewOrder();
        order.CompletePreparation();
        order.Cancel(DateTimeOffset.UnixEpoch);
        var pendingBefore = order.GetPendingEvents().Count;

        order.RequestRemake(1, DateTimeOffset.UnixEpoch.AddMinutes(1));

        order.GetPendingEvents().Count.ShouldBe(pendingBefore);
        order.IsCanceled.ShouldBeTrue();
        order.Remake.ShouldBe(0);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void RequestRemake_WithRemakeBelowOne_ThrowsArgumentException(int remake)
    {
        var order = NewOrder();
        order.CompletePreparation();
        var pendingBefore = order.GetPendingEvents().Count;

        Should.Throw<ArgumentException>(() => order.RequestRemake(remake, DateTimeOffset.UnixEpoch));

        order.GetPendingEvents().Count.ShouldBe(pendingBefore);
    }

    [Fact]
    public void StartAndComplete_AfterARemake_CarryTheRemake()
    {
        var order = NewOrder();
        order.StartPreparation();
        order.CompletePreparation();
        order.GetPendingEvents().OfType<OrderPrepared>().Single().Remake.ShouldBe(0);
        order.RequestRemake(1, DateTimeOffset.UnixEpoch);
        var pendingBefore = order.GetPendingEvents().Count;

        order.StartPreparation();
        order.StartPreparation();
        order.CompletePreparation();

        var afterRemake = order.GetPendingEvents().Skip(pendingBefore).ToArray();
        afterRemake.Length.ShouldBe(2);
        afterRemake[0].ShouldBeOfType<OrderPreparationStarted>().Remake.ShouldBe(1);
        afterRemake[1].ShouldBeOfType<OrderPrepared>().Remake.ShouldBe(1);
        order.IsCompleted.ShouldBeTrue();
    }

    [Fact]
    public void IsOpen_FromPlacementUntilCompletionOrCancel_AndAgainAfterARemake()
    {
        // The repository constructs this empty aggregate before applying the first event.
        var unplaced = (BaristaOrder)Activator.CreateInstance(typeof(BaristaOrder), nonPublic: true);
        unplaced.IsOpen.ShouldBeFalse();
        BaristaOrder.CanceledBeforePlaced(Guid.NewGuid(), DateTimeOffset.UnixEpoch).IsOpen.ShouldBeFalse();

        var order = NewOrder();
        order.IsOpen.ShouldBeTrue();
        order.StartPreparation();
        order.IsOpen.ShouldBeTrue();
        order.CompletePreparation();
        order.IsOpen.ShouldBeFalse();
        order.RequestRemake(1, DateTimeOffset.UnixEpoch);
        order.IsOpen.ShouldBeTrue();
        order.Cancel(DateTimeOffset.UnixEpoch.AddMinutes(1));
        order.IsOpen.ShouldBeFalse();

        var canceled = NewOrder();
        canceled.Cancel(DateTimeOffset.UnixEpoch);
        canceled.IsOpen.ShouldBeFalse();
    }

    [Fact]
    public void Version_IsTheRevisionOfTheLastEvent()
    {
        var order = NewOrder();
        order.Version.ShouldBe(0);
        order.StartPreparation();
        order.Version.ShouldBe(1);
        order.CompletePreparation();
        order.Version.ShouldBe(2);
        order.RequestRemake(1, DateTimeOffset.UnixEpoch);
        order.Version.ShouldBe(3);
    }

    [Fact]
    public void ToTicket_CarriesTheStoredStateAtTheGivenVersion()
    {
        var order = NewOrder();
        order.CompletePreparation();
        order.RequestRemake(2, DateTimeOffset.UnixEpoch);
        order.StartPreparation();

        var ticket = order.ToTicket(7);

        ticket.Id.ShouldBe(order.Id);
        ticket.Version.ShouldBe(7);
        ticket.Remake.ShouldBe(2);
        ticket.Customer.ShouldBe(order.Customer);
        ticket.Items.ShouldBe(order.Items);
        ticket.OrderPlacedAt.ShouldBe(order.OrderPlacedAt.Value);
        ticket.PreparationStartedAt.ShouldNotBeNull().ShouldBe(order.PreparationStartedAt.Value);
    }

    private static BaristaOrder NewOrder() => new(Guid.NewGuid(), [new(Guid.NewGuid(), "Latte", 1, 4)], "John Doe");
}
