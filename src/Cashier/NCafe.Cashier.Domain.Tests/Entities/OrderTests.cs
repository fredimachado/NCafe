using NCafe.Cashier.Domain.Entities;
using NCafe.Cashier.Domain.Events;
using NCafe.Cashier.Domain.Exceptions;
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

    // The cashier quoted the line: more units of a product already on the order are added at the line's first name and
    // price, in the stored event as in the aggregate.
    [Fact]
    public void AddItem_ForAProductAlreadyOnTheOrder_KeepsTheLinesNameAndPrice()
    {
        var latte = Guid.NewGuid();
        var order = new Order(Guid.NewGuid(), "cashier-1", DateTimeOffset.UtcNow);
        order.AddItem(new OrderItem(latte, "Latte", 1, 4m));

        order.AddItem(new OrderItem(latte, "Flat white", 1, 5m));

        var added = order.GetPendingEvents().Last().ShouldBeOfType<OrderItemAdded>();
        (added.Name, added.Price, added.Quantity).ShouldBe(("Latte", 4m, 1));
        var line = order.Items.ShouldHaveSingleItem();
        (line.Name, line.Price, line.Quantity).ShouldBe(("Latte", 4m, 2));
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
        @event.Total.ShouldBe(order.Total);
        @event.Total.ShouldBe(18m);
    }

    [Fact]
    public void StartPreparation_OnPlacedOrder_RaisesOrderPreparationStarted()
    {
        // Arrange
        var order = PlacedOrder();
        var startedAt = DateTimeOffset.UtcNow;

        // Act
        order.StartPreparation(startedAt);

        // Assert
        var @event = order.GetPendingEvents().Last().ShouldBeOfType<OrderPreparationStarted>();
        @event.Id.ShouldBe(order.Id);
        @event.StartedAt.ShouldBe(startedAt);
        order.Status.ShouldBe(OrderStatus.Preparing);
    }

    [Fact]
    public void Complete_OnPlacedOrder_RaisesOrderCompleted()
    {
        // Arrange
        var order = PlacedOrder();
        var completedAt = DateTimeOffset.UtcNow;

        // Act
        order.Complete(completedAt);

        // Assert
        var @event = order.GetPendingEvents().Last().ShouldBeOfType<OrderCompleted>();
        @event.Id.ShouldBe(order.Id);
        @event.CompletedAt.ShouldBe(completedAt);
        order.Status.ShouldBe(OrderStatus.Completed);
    }

    [Fact]
    public void Complete_OnPreparingOrder_RaisesOrderCompleted()
    {
        // Arrange
        var order = PlacedOrder();
        order.StartPreparation(DateTimeOffset.UtcNow);

        // Act
        order.Complete(DateTimeOffset.UtcNow);

        // Assert
        order.GetPendingEvents().Last().ShouldBeOfType<OrderCompleted>();
        order.Status.ShouldBe(OrderStatus.Completed);
    }

    [Fact]
    public void HandOver_OnCompletedOrder_RaisesOrderHandedOver()
    {
        var order = PlacedOrder();
        var handedOverAt = DateTimeOffset.UtcNow;
        order.Complete(handedOverAt.AddMinutes(-1));

        order.HandOver(handedOverAt);

        var @event = order.GetPendingEvents().Last().ShouldBeOfType<OrderHandedOver>();
        @event.Id.ShouldBe(order.Id);
        @event.HandedOverAt.ShouldBe(handedOverAt);
        order.Status.ShouldBe(OrderStatus.HandedOver);
    }

    [Theory]
    [InlineData(nameof(OrderStatus.New))]
    [InlineData(nameof(OrderStatus.Placed))]
    [InlineData(nameof(OrderStatus.Preparing))]
    public void HandOver_BeforeItIsReady_Throws(string status)
    {
        var now = DateTimeOffset.UtcNow;
        var initialStatus = Enum.Parse<OrderStatus>(status);
        var order = initialStatus == OrderStatus.New ? new Order(Guid.NewGuid(), "cashier-1", now) : PlacedOrder();
        if (initialStatus == OrderStatus.Preparing)
        {
            order.StartPreparation(now);
        }
        var before = order.GetPendingEvents().Count;

        Should.Throw<CannotHandOverOrderException>(() => order.HandOver(now)).OrderId.ShouldBe(order.Id);

        order.GetPendingEvents().Count.ShouldBe(before);
        order.Status.ShouldBe(initialStatus);
    }

    [Fact]
    public void HandOver_Twice_RaisesOneEvent()
    {
        var order = PlacedOrder();
        var now = DateTimeOffset.UtcNow;
        order.Complete(now);

        order.HandOver(now.AddMinutes(1));
        order.HandOver(now.AddMinutes(2));

        order.GetPendingEvents().OfType<OrderHandedOver>().ShouldHaveSingleItem();
    }

    [Fact]
    public void HandOver_WithDefaultTime_ThrowsArgumentException()
    {
        var order = PlacedOrder();
        order.Complete(DateTimeOffset.UtcNow);

        Should.Throw<ArgumentException>(() => order.HandOver(default));
    }

    // S = Barista's start message, C = its completion message, in the order and repetition they arrive.
    [Theory]
    [InlineData("S", false)]
    [InlineData("SS", false)]
    [InlineData("C", true)]
    [InlineData("SC", true)]
    [InlineData("CS", true)]
    [InlineData("SSC", true)]
    [InlineData("CCSS", true)]
    public void BaristaProgress_InAnyOrderAndRepetition_EndsAtTheFurthestStep(string steps, bool completed)
    {
        // Arrange
        var order = PlacedOrder();
        var before = order.GetPendingEvents().Count;

        // Act
        foreach (var step in steps)
        {
            if (step == 'S')
            {
                order.StartPreparation(DateTimeOffset.UtcNow);
            }
            else
            {
                order.Complete(DateTimeOffset.UtcNow);
            }
        }

        // Assert
        order.Status.ShouldBe(completed ? OrderStatus.Completed : OrderStatus.Preparing);
        var appended = order.GetPendingEvents().Skip(before).ToArray();
        appended.OfType<OrderPreparationStarted>().Count().ShouldBeLessThanOrEqualTo(1);
        appended.OfType<OrderCompleted>().Count().ShouldBeLessThanOrEqualTo(1);
        appended.SkipWhile(e => e is not OrderCompleted).Skip(1).ShouldBeEmpty();
    }

    [Theory]
    [InlineData("S")]
    [InlineData("C")]
    [InlineData("CS")]
    public void BaristaProgress_AfterHandOver_ChangesNothing(string steps)
    {
        var order = PlacedOrder();
        var now = DateTimeOffset.UtcNow;
        order.Complete(now);
        order.HandOver(now.AddMinutes(1));
        var before = order.GetPendingEvents().Count;

        foreach (var step in steps)
        {
            if (step == 'S')
            {
                order.StartPreparation(now);
            }
            else
            {
                order.Complete(now);
            }
        }

        order.GetPendingEvents().Count.ShouldBe(before);
        order.Status.ShouldBe(OrderStatus.HandedOver);
    }

    [Fact]
    public void BaristaProgress_OnNewOrder_Throws()
    {
        // Arrange
        var order = new Order(Guid.NewGuid(), "cashier-1", DateTimeOffset.UtcNow);
        order.AddItem(new OrderItem(Guid.NewGuid(), "Latte", 1, 4m));
        var before = order.GetPendingEvents().Count;

        // Act & Assert
        Should.Throw<CannotPrepareOrderException>(() => order.StartPreparation(DateTimeOffset.UtcNow)).OrderId.ShouldBe(order.Id);
        Should.Throw<CannotPrepareOrderException>(() => order.Complete(DateTimeOffset.UtcNow)).OrderId.ShouldBe(order.Id);
        order.GetPendingEvents().Count.ShouldBe(before);
        order.Status.ShouldBe(OrderStatus.New);
    }

    [Fact]
    public void StartPreparation_WithDefaultTime_ThrowsArgumentException()
    {
        var order = PlacedOrder();

        Should.Throw<ArgumentException>(() => order.StartPreparation(default));
    }

    [Fact]
    public void Complete_WithDefaultTime_ThrowsArgumentException()
    {
        var order = PlacedOrder();

        Should.Throw<ArgumentException>(() => order.Complete(default));
    }

    private static Order PlacedOrder()
    {
        var order = new Order(Guid.NewGuid(), "cashier-1", DateTimeOffset.UtcNow);
        order.AddItem(new OrderItem(Guid.NewGuid(), "Latte", 1, 4m));
        order.PlaceOrder(new Customer("John Doe"), DateTimeOffset.UtcNow);
        return order;
    }
}
