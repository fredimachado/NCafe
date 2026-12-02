using NCafe.Cashier.Domain.Entities;
using NCafe.Cashier.Domain.Events;
using NCafe.Cashier.Domain.ValueObjects;

namespace NCafe.Cashier.Domain.Tests.Entities;

public class OrderTests
{
    [Fact]
    public void GivenNewOrder_ShouldHaveAppliedOrderCreatedEvent()
    {
        // Arrange
        var id = Guid.NewGuid();
        var createdBy = "cashier-1";
        var createdAt = DateTimeOffset.UtcNow;

        // Act
        var order = new Order(id, createdBy, createdAt);

        // Assert
        var @event = order.GetPendingEvents().ShouldHaveSingleItem();
        @event.ShouldBeOfType<OrderCreated>();

        order.Id.ShouldBe(id);
        order.CreatedBy.ShouldBe(createdBy);
        order.CreatedAt.ShouldBe(createdAt);
    }

    [Fact]
    public void PlaceOrder_RaisesOrderPlacedWithItemSnapshot()
    {
        // Arrange
        var latte = Guid.NewGuid();
        var mocha = Guid.NewGuid();
        var order = new Order(Guid.NewGuid(), "cashier-1", DateTimeOffset.UtcNow);
        order.AddItem(new OrderItem(latte, "Latte", 1, 4m));
        order.AddItem(new OrderItem(latte, "Latte", 1, 4m));
        order.AddItem(new OrderItem(mocha, "Mocha", 2, 5m));

        // Act
        order.PlaceOrder(new Customer("John Doe"), DateTimeOffset.UtcNow);

        // Assert
        var @event = order.GetPendingEvents().Last().ShouldBeOfType<OrderPlaced>();
        @event.Items.ShouldBe(
        [
            new OrderPlacedItem(latte, "Latte", 2, 4m),
            new OrderPlacedItem(mocha, "Mocha", 2, 5m),
        ]);
    }
}
