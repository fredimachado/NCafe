using NCafe.Cashier.Domain.Entities;
using NCafe.Cashier.Domain.Events;
using NCafe.Cashier.Domain.Exceptions;
using NCafe.Cashier.Domain.Payments;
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
        Pay(order, handedOverAt);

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
        Pay(order, now);

        order.HandOver(now.AddMinutes(1));
        order.HandOver(now.AddMinutes(2));

        order.GetPendingEvents().OfType<OrderHandedOver>().ShouldHaveSingleItem();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void HandOver_CompletedButNotPaid_ThrowsCannotHandOverUnpaid(bool declined)
    {
        var order = PlacedOrder();
        var now = DateTimeOffset.UtcNow;
        order.Complete(now);
        if (declined)
        {
            order.RecordPayment(order.ChargeFor(), new PaymentResult.Declined("Card declined."), now);
        }
        var before = order.GetPendingEvents().Count;

        Should.Throw<CannotHandOverUnpaidOrderException>(() => order.HandOver(now)).OrderId.ShouldBe(order.Id);

        order.GetPendingEvents().Count.ShouldBe(before);
        order.Status.ShouldBe(OrderStatus.Completed);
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
        Pay(order, now);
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

    [Theory]
    [InlineData(nameof(OrderStatus.Placed))]
    [InlineData(nameof(OrderStatus.Preparing))]
    [InlineData(nameof(OrderStatus.Completed))]
    public void ChargeFor_OnPlacedPreparingOrCompletedOrder_AsksForTheTotalAsAttemptOne(string status)
    {
        var order = PlacedOrderAt(Enum.Parse<OrderStatus>(status));

        var charge = order.ChargeFor();

        charge.ShouldBe(new PaymentCharge(order.Id, 1, order.Total));
        charge.IdempotencyKey.ShouldBe($"{order.Id:N}-1");
    }

    [Fact]
    public void ChargeFor_OnNewOrder_ThrowsCannotPay()
    {
        var order = new Order(Guid.NewGuid(), "cashier-1", DateTimeOffset.UtcNow);
        var before = order.GetPendingEvents().Count;

        Should.Throw<CannotPayOrderException>(() => order.ChargeFor()).OrderId.ShouldBe(order.Id);

        order.GetPendingEvents().Count.ShouldBe(before);
    }

    [Theory]
    [InlineData(nameof(OrderStatus.Placed))]
    [InlineData(nameof(OrderStatus.Preparing))]
    [InlineData(nameof(OrderStatus.Completed))]
    public void RecordPayment_Approved_RaisesOrderPaidAndKeepsPreparationStatus(string status)
    {
        var initialStatus = Enum.Parse<OrderStatus>(status);
        var order = PlacedOrderAt(initialStatus);
        var paidAt = DateTimeOffset.UtcNow;

        order.RecordPayment(order.ChargeFor(), new PaymentResult.Approved("payment-1"), paidAt);

        var paid = order.GetPendingEvents().Last().ShouldBeOfType<OrderPaid>();
        (paid.Id, paid.Attempt, paid.Amount, paid.Reference, paid.PaidAt)
            .ShouldBe((order.Id, 1, order.Total, "payment-1", paidAt));
        order.Payment.ShouldBe(PaymentStatus.Paid);
        order.Status.ShouldBe(initialStatus);
    }

    [Fact]
    public void RecordPayment_Declined_RaisesDeclineAndTheNextChargeIsAttemptTwo()
    {
        var order = PlacedOrder();
        var first = order.ChargeFor();
        var declinedAt = DateTimeOffset.UtcNow;

        order.RecordPayment(first, new PaymentResult.Declined("Card declined."), declinedAt);

        var declined = order.GetPendingEvents().Last().ShouldBeOfType<OrderPaymentDeclined>();
        (declined.Id, declined.Attempt, declined.Amount, declined.Reason, declined.DeclinedAt)
            .ShouldBe((order.Id, 1, order.Total, "Card declined.", declinedAt));
        order.Payment.ShouldBe(PaymentStatus.Declined);
        var next = order.ChargeFor();
        next.Attempt.ShouldBe(2);
        next.IdempotencyKey.ShouldNotBe(first.IdempotencyKey);
    }

    [Fact]
    public void ChargeFor_WithoutARecordedOutcome_ReturnsTheSameCharge()
    {
        var order = PlacedOrder();
        var before = order.GetPendingEvents().Count;

        var first = order.ChargeFor();
        var retry = order.ChargeFor();

        retry.ShouldBe(first);
        retry.IdempotencyKey.ShouldBe(first.IdempotencyKey);
        order.GetPendingEvents().Count.ShouldBe(before);
    }

    [Fact]
    public void ChargeFor_AfterPaid_ReturnsNullAndRaisesNothing()
    {
        var order = PlacedOrder();
        order.RecordPayment(order.ChargeFor(), new PaymentResult.Approved("payment-1"), DateTimeOffset.UtcNow);
        var before = order.GetPendingEvents().Count;

        order.ChargeFor().ShouldBeNull();

        order.GetPendingEvents().Count.ShouldBe(before);
        order.GetPendingEvents().OfType<OrderPaid>().ShouldHaveSingleItem();
    }

    [Fact]
    public void RecordPayment_ForAnAttemptAlreadyRecorded_ThrowsArgumentException()
    {
        var order = PlacedOrder();
        var charge = order.ChargeFor();
        var result = new PaymentResult.Declined("Card declined.");
        var now = DateTimeOffset.UtcNow;
        order.RecordPayment(charge, result, now);
        var before = order.GetPendingEvents().Count;

        Should.Throw<ArgumentException>(() => order.RecordPayment(charge, result, now));

        order.GetPendingEvents().Count.ShouldBe(before);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void BaristaProgress_AfterPaymentOrDecline_AdvancesAndKeepsPayment(bool approved)
    {
        var order = PlacedOrder();
        var now = DateTimeOffset.UtcNow;
        PaymentResult result = approved ? new PaymentResult.Approved("payment-1") : new PaymentResult.Declined("Card declined.");
        var payment = approved ? PaymentStatus.Paid : PaymentStatus.Declined;

        order.RecordPayment(order.ChargeFor(), result, now);
        order.Status.ShouldBe(OrderStatus.Placed);

        order.StartPreparation(now.AddMinutes(1));
        order.Status.ShouldBe(OrderStatus.Preparing);
        order.Payment.ShouldBe(payment);

        order.Complete(now.AddMinutes(2));
        order.Status.ShouldBe(OrderStatus.Completed);
        order.Payment.ShouldBe(payment);
    }

    [Fact]
    public void RecordPayment_WithDefaultTime_ThrowsArgumentException()
    {
        var order = PlacedOrder();
        var before = order.GetPendingEvents().Count;

        Should.Throw<ArgumentException>(() =>
            order.RecordPayment(order.ChargeFor(), new PaymentResult.Approved("payment-1"), default));

        order.GetPendingEvents().Count.ShouldBe(before);
    }

    private static void Pay(Order order, DateTimeOffset at) =>
        order.RecordPayment(order.ChargeFor(), new PaymentResult.Approved("ref-1"), at);

    private static Order PlacedOrderAt(OrderStatus status)
    {
        var order = PlacedOrder();
        if (status == OrderStatus.Preparing)
        {
            order.StartPreparation(DateTimeOffset.UtcNow);
        }
        else if (status == OrderStatus.Completed)
        {
            order.Complete(DateTimeOffset.UtcNow);
        }

        return order;
    }

    private static Order PlacedOrder()
    {
        var order = new Order(Guid.NewGuid(), "cashier-1", DateTimeOffset.UtcNow);
        order.AddItem(new OrderItem(Guid.NewGuid(), "Latte", 1, 4m));
        order.PlaceOrder(new Customer("John Doe"), DateTimeOffset.UtcNow);
        return order;
    }
}
