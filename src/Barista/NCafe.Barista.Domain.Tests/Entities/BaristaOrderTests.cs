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

    private static BaristaOrder NewOrder() => new(Guid.NewGuid(), [new(Guid.NewGuid(), "Latte", 1, 4)], "John Doe");
}
