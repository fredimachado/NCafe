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

    private static BaristaOrder NewOrder() => new(Guid.NewGuid(), [new(Guid.NewGuid(), "Latte", 1, 4)], "John Doe");
}
