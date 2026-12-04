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

    // OrderItemRemoved subtracts its quantity, so a negative one would add units and zero would store an empty change.
    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void RemoveItem_WithQuantityBelowOne_Throws_AndRaisesNothing(int quantity)
    {
        var latte = Guid.NewGuid();
        var order = new Order(Guid.NewGuid(), "cashier-1", DateTimeOffset.UtcNow);
        order.AddItem(new OrderItem(latte, "Latte", 2, 4m));
        var before = order.GetPendingEvents().Count;

        Should.Throw<InvalidOrderItemQuantityException>(() => order.RemoveItem(latte, quantity)).Message
              .ShouldBe($"The quantity '{quantity}' must be greater than zero.");

        order.GetPendingEvents().Count.ShouldBe(before);
        (order.Items.ShouldHaveSingleItem().Quantity, order.Total).ShouldBe((2, 8m));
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
        order.StartPreparation(startedAt, remake: 0);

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
        order.Complete(completedAt, remake: 0);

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
        order.StartPreparation(DateTimeOffset.UtcNow, remake: 0);

        // Act
        order.Complete(DateTimeOffset.UtcNow, remake: 0);

        // Assert
        order.GetPendingEvents().Last().ShouldBeOfType<OrderCompleted>();
        order.Status.ShouldBe(OrderStatus.Completed);
    }

    [Fact]
    public void HandOver_OnCompletedOrder_RaisesOrderHandedOver()
    {
        var order = PlacedOrder();
        var handedOverAt = DateTimeOffset.UtcNow;
        order.Complete(handedOverAt.AddMinutes(-1), remake: 0);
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
            order.StartPreparation(now, remake: 0);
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
        order.Complete(now, remake: 0);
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
        order.Complete(now, remake: 0);
        if (declined)
        {
            order.RecordPayment(Request(order).Charge, new PaymentResult.Declined("Card declined."), now);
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
        order.Complete(DateTimeOffset.UtcNow, remake: 0);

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
                order.StartPreparation(DateTimeOffset.UtcNow, remake: 0);
            }
            else
            {
                order.Complete(DateTimeOffset.UtcNow, remake: 0);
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
        order.Complete(now, remake: 0);
        Pay(order, now);
        order.HandOver(now.AddMinutes(1));
        var before = order.GetPendingEvents().Count;

        foreach (var step in steps)
        {
            if (step == 'S')
            {
                order.StartPreparation(now, remake: 0);
            }
            else
            {
                order.Complete(now, remake: 0);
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
        Should.Throw<CannotPrepareOrderException>(() => order.StartPreparation(DateTimeOffset.UtcNow, remake: 0)).OrderId.ShouldBe(order.Id);
        Should.Throw<CannotPrepareOrderException>(() => order.Complete(DateTimeOffset.UtcNow, remake: 0)).OrderId.ShouldBe(order.Id);
        order.GetPendingEvents().Count.ShouldBe(before);
        order.Status.ShouldBe(OrderStatus.New);
    }

    // I5: Barista learns a remake number only from Cashier's own stored request, so a higher one is a broken message.
    [Theory]
    [InlineData('S')]
    [InlineData('C')]
    public void BaristaProgress_ForARemakeNotRequested_ThrowsAndRaisesNothing(char step)
    {
        var order = PlacedOrder();
        var before = order.GetPendingEvents().Count;

        var exception = Should.Throw<ArgumentOutOfRangeException>(() => Progress(order, step, remake: 1));

        exception.ParamName.ShouldBe("remake");
        order.GetPendingEvents().Count.ShouldBe(before);
        order.Status.ShouldBe(OrderStatus.Placed);
    }

    [Theory]
    [InlineData('S')]
    [InlineData('C')]
    public void BaristaProgress_WithANegativeRemake_ThrowsArgumentException(char step)
    {
        var order = PlacedOrder();
        var before = order.GetPendingEvents().Count;

        Should.Throw<ArgumentException>(() => Progress(order, step, remake: -1));

        order.GetPendingEvents().Count.ShouldBe(before);
    }

    [Fact]
    public void StartPreparation_WithDefaultTime_ThrowsArgumentException()
    {
        var order = PlacedOrder();

        Should.Throw<ArgumentException>(() => order.StartPreparation(default, remake: 0));
    }

    [Fact]
    public void Complete_WithDefaultTime_ThrowsArgumentException()
    {
        var order = PlacedOrder();

        Should.Throw<ArgumentException>(() => order.Complete(default, remake: 0));
    }

    [Theory]
    [InlineData(nameof(OrderStatus.Placed))]
    [InlineData(nameof(OrderStatus.Preparing))]
    [InlineData(nameof(OrderStatus.Completed))]
    public void RequestCharge_OnPlacedPreparingOrCompletedOrder_RecordsTheRequestForAttemptOne(string status)
    {
        var order = PlacedOrderAt(Enum.Parse<OrderStatus>(status));
        var requestedAt = DateTimeOffset.UtcNow;

        var requested = order.RequestCharge(new PaymentToken(ApprovingToken), requestedAt);

        requested.Charge.ShouldBe(new PaymentCharge(order.Id, 1, order.Total));
        requested.Charge.IdempotencyKey.ShouldBe($"{order.Id:N}-1");
        requested.Token.ShouldBe(new PaymentToken(ApprovingToken));
        var @event = order.GetPendingEvents().Last().ShouldBeOfType<OrderChargeRequested>();
        (@event.Id, @event.Attempt, @event.Amount, @event.PaymentToken, @event.RequestedAt)
            .ShouldBe((order.Id, 1, order.Total, ApprovingToken, requestedAt));
        order.UnresolvedCharge.ShouldBe(requested);
    }

    [Fact]
    public void RequestCharge_OnNewOrder_ThrowsCannotPay()
    {
        var order = new Order(Guid.NewGuid(), "cashier-1", DateTimeOffset.UtcNow);
        var before = order.GetPendingEvents().Count;

        Should.Throw<CannotPayOrderException>(() => Request(order)).OrderId.ShouldBe(order.Id);

        order.GetPendingEvents().Count.ShouldBe(before);
    }

    [Theory]
    [InlineData(nameof(OrderStatus.Canceled))]
    [InlineData(nameof(OrderStatus.Abandoned))]
    public void RequestCharge_OnCanceledOrAbandonedOrder_ThrowsCannotPay(string status)
    {
        var order = Enum.Parse<OrderStatus>(status) == OrderStatus.Canceled ? PlacedOrder() : CartOrder();
        order.Cancel(DateTimeOffset.UtcNow);
        var before = order.GetPendingEvents().Count;

        Should.Throw<CannotPayOrderException>(() => Request(order)).OrderId.ShouldBe(order.Id);

        order.GetPendingEvents().Count.ShouldBe(before);
        order.UnresolvedCharge.ShouldBeNull();
    }

    // A repeat pay on a Paid order answers Paid, but not once the order is canceled: its money is being returned.
    [Fact]
    public void RequestCharge_OnACanceledPaidOrder_ThrowsCannotPay()
    {
        var order = CanceledPaidOrder();
        var before = order.GetPendingEvents().Count;

        Should.Throw<CannotPayOrderException>(() => Request(order)).OrderId.ShouldBe(order.Id);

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

        order.RecordPayment(Request(order).Charge, new PaymentResult.Approved("payment-1"), paidAt);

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
        var first = Request(order).Charge;
        var declinedAt = DateTimeOffset.UtcNow;

        order.RecordPayment(first, new PaymentResult.Declined("Card declined."), declinedAt);

        var declined = order.GetPendingEvents().Last().ShouldBeOfType<OrderPaymentDeclined>();
        (declined.Id, declined.Attempt, declined.Amount, declined.Reason, declined.DeclinedAt)
            .ShouldBe((order.Id, 1, order.Total, "Card declined.", declinedAt));
        order.Payment.ShouldBe(PaymentStatus.Declined);
        var next = Request(order, "tok_other_card");
        next.Charge.Attempt.ShouldBe(2);
        next.Charge.IdempotencyKey.ShouldNotBe(first.IdempotencyKey);
        next.Token.Value.ShouldBe("tok_other_card");
    }

    // The gateway promises the first answer only for the same key and token, so the stored request is repeated as it was.
    [Fact]
    public void RequestCharge_WhileAnAttemptIsUnresolved_ReturnsItWithItsStoredTokenAndRaisesNothing()
    {
        var order = PlacedOrder();
        var first = Request(order, ApprovingToken);
        var before = order.GetPendingEvents().Count;

        var again = Request(order, "tok_decline");

        again.ShouldBe(first);
        again.Token.Value.ShouldBe(ApprovingToken);
        again.Charge.IdempotencyKey.ShouldBe($"{order.Id:N}-1");
        order.GetPendingEvents().Count.ShouldBe(before);
        order.UnresolvedCharge.ShouldBe(first);
    }

    [Fact]
    public void RequestCharge_AfterPaid_ReturnsNullAndRaisesNothing()
    {
        var order = PlacedOrder();
        Pay(order, DateTimeOffset.UtcNow);
        var before = order.GetPendingEvents().Count;

        Request(order).ShouldBeNull();

        order.GetPendingEvents().Count.ShouldBe(before);
        order.GetPendingEvents().OfType<OrderPaid>().ShouldHaveSingleItem();
    }

    [Fact]
    public void RecordPayment_ForAnAttemptAlreadyRecorded_ThrowsArgumentException()
    {
        var order = PlacedOrder();
        var charge = Request(order).Charge;
        var result = new PaymentResult.Declined("Card declined.");
        var now = DateTimeOffset.UtcNow;
        order.RecordPayment(charge, result, now);
        var before = order.GetPendingEvents().Count;

        Should.Throw<ArgumentException>(() => order.RecordPayment(charge, result, now));

        order.GetPendingEvents().Count.ShouldBe(before);
    }

    // An answer is recorded only for an attempt whose request is stored, so no money is taken that a cancel cannot find.
    [Fact]
    public void RecordPayment_WithoutAStoredRequest_ThrowsArgumentException()
    {
        var order = PlacedOrder();
        var before = order.GetPendingEvents().Count;

        Should.Throw<ArgumentException>(() => order.RecordPayment(
            new PaymentCharge(order.Id, 1, order.Total), new PaymentResult.Approved("ref-1"), DateTimeOffset.UtcNow));

        order.GetPendingEvents().Count.ShouldBe(before);
        order.Payment.ShouldBe(PaymentStatus.Unpaid);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnAnswer_ResolvesTheCharge(bool approved)
    {
        var order = PlacedOrder();
        var requested = Request(order);
        PaymentResult result = approved ? new PaymentResult.Approved("ref-1") : new PaymentResult.Declined("Card declined.");

        order.RecordPayment(requested.Charge, result, DateTimeOffset.UtcNow);

        order.UnresolvedCharge.ShouldBeNull();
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

        order.RecordPayment(Request(order).Charge, result, now);
        order.Status.ShouldBe(OrderStatus.Placed);

        order.StartPreparation(now.AddMinutes(1), remake: 0);
        order.Status.ShouldBe(OrderStatus.Preparing);
        order.Payment.ShouldBe(payment);

        order.Complete(now.AddMinutes(2), remake: 0);
        order.Status.ShouldBe(OrderStatus.Completed);
        order.Payment.ShouldBe(payment);
    }

    [Fact]
    public void RecordPayment_WithDefaultTime_ThrowsArgumentException()
    {
        var order = PlacedOrder();
        var charge = Request(order).Charge;
        var before = order.GetPendingEvents().Count;

        Should.Throw<ArgumentException>(() => order.RecordPayment(charge, new PaymentResult.Approved("payment-1"), default));

        order.GetPendingEvents().Count.ShouldBe(before);
    }

    [Fact]
    public void Cancel_Cart_RaisesOrderAbandonedAndEndsAbandoned()
    {
        var order = CartOrder();
        var abandonedAt = DateTimeOffset.UtcNow;

        order.Cancel(abandonedAt);

        var @event = order.GetPendingEvents().Last().ShouldBeOfType<OrderAbandoned>();
        (@event.Id, @event.AbandonedAt).ShouldBe((order.Id, abandonedAt));
        order.Status.ShouldBe(OrderStatus.Abandoned);
    }

    [Theory]
    [InlineData(nameof(OrderStatus.Placed))]
    [InlineData(nameof(OrderStatus.Preparing))]
    [InlineData(nameof(OrderStatus.Completed))]
    public void Cancel_PlacedPreparingOrCompleted_RaisesOrderCanceled(string status)
    {
        var order = PlacedOrderAt(Enum.Parse<OrderStatus>(status));
        var canceledAt = DateTimeOffset.UtcNow;

        order.Cancel(canceledAt);

        var @event = order.GetPendingEvents().Last().ShouldBeOfType<OrderCanceled>();
        (@event.Id, @event.CanceledAt).ShouldBe((order.Id, canceledAt));
        order.Status.ShouldBe(OrderStatus.Canceled);
    }

    [Fact]
    public void Cancel_HandedOver_ThrowsCannotCancelAndRaisesNothing()
    {
        var order = ReadyOrder();
        order.HandOver(DateTimeOffset.UtcNow);
        var before = order.GetPendingEvents().Count;

        var exception = Should.Throw<CannotCancelOrderException>(() => order.Cancel(DateTimeOffset.UtcNow));

        exception.OrderId.ShouldBe(order.Id);
        exception.Message.ShouldBe($"Cannot cancel order '{order.Id}' after it was handed over.");
        order.GetPendingEvents().Count.ShouldBe(before);
        order.Status.ShouldBe(OrderStatus.HandedOver);
    }

    [Fact]
    public void Cancel_WithDefaultTime_ThrowsArgumentException()
    {
        var order = PlacedOrder();

        Should.Throw<ArgumentException>(() => order.Cancel(default));
    }

    [Fact]
    public void CartWrites_AfterAbandon_AreRefused()
    {
        var order = CartOrder();
        var latte = order.Items.ShouldHaveSingleItem().ProductId;
        order.Cancel(DateTimeOffset.UtcNow);
        var before = order.GetPendingEvents().Count;

        Should.Throw<CannotAddItemToOrderException>(() => order.AddItem(new OrderItem(Guid.NewGuid(), "Mocha", 1, 5m)));
        Should.Throw<CannotRemoveItemFromOrderException>(() => order.RemoveItem(latte, 1));
        Should.Throw<CannotPlaceOrderException>(() => order.PlaceOrder(new Customer("Ana"), DateTimeOffset.UtcNow));

        order.GetPendingEvents().Count.ShouldBe(before);
        order.Status.ShouldBe(OrderStatus.Abandoned);
    }

    // An abandoned cart never reached Barista, so progress for it is a fault, as for a cart.
    [Fact]
    public void BaristaProgress_OnAbandonedCart_Throws()
    {
        var order = CartOrder();
        order.Cancel(DateTimeOffset.UtcNow);
        var before = order.GetPendingEvents().Count;

        Should.Throw<CannotPrepareOrderException>(() => order.StartPreparation(DateTimeOffset.UtcNow, remake: 0)).OrderId.ShouldBe(order.Id);
        Should.Throw<CannotPrepareOrderException>(() => order.Complete(DateTimeOffset.UtcNow, remake: 0)).OrderId.ShouldBe(order.Id);

        order.GetPendingEvents().Count.ShouldBe(before);
        order.Status.ShouldBe(OrderStatus.Abandoned);
    }

    // C-I1. S = Barista's start message, C = its completion message, X = the cashier's cancel, in the order and repetition
    // they arrive.
    [Theory]
    [InlineData("X")]
    [InlineData("XS")]
    [InlineData("XC")]
    [InlineData("SX")]
    [InlineData("CX")]
    [InlineData("SXC")]
    [InlineData("SCX")]
    [InlineData("CXS")]
    [InlineData("XSXC")]
    [InlineData("CCXSS")]
    public void BaristaProgress_AroundACancel_InAnyOrderAndRepetition_EndsCanceled(string steps)
    {
        var order = PlacedOrder();
        var before = order.GetPendingEvents().Count;

        foreach (var step in steps)
        {
            switch (step)
            {
                case 'S':
                    order.StartPreparation(DateTimeOffset.UtcNow, remake: 0);
                    break;
                case 'C':
                    order.Complete(DateTimeOffset.UtcNow, remake: 0);
                    break;
                default:
                    order.Cancel(DateTimeOffset.UtcNow);
                    break;
            }
        }

        order.Status.ShouldBe(OrderStatus.Canceled);
        var appended = order.GetPendingEvents().Skip(before).ToArray();
        appended.OfType<OrderCanceled>().ShouldHaveSingleItem();
        appended.SkipWhile(e => e is not OrderCanceled).Skip(1).ShouldBeEmpty();
    }

    // C-I2.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Cancel_Twice_RaisesOneEvent(bool placed)
    {
        var order = placed ? PlacedOrder() : CartOrder();
        var before = order.GetPendingEvents().Count;

        order.Cancel(DateTimeOffset.UtcNow);
        order.Cancel(DateTimeOffset.UtcNow.AddMinutes(1));

        order.GetPendingEvents().Skip(before).ShouldHaveSingleItem();
    }

    [Theory]
    [InlineData("Placed")]
    [InlineData("CompletedAndPaid")]
    [InlineData("Abandoned")]
    public void RefundFor_NotCanceled_ThrowsCannotRefund(string state)
    {
        var order = state switch
        {
            "Placed" => PlacedOrder(),
            "CompletedAndPaid" => ReadyOrder(),
            _ => CartOrder(),
        };
        if (state == "Abandoned")
        {
            order.Cancel(DateTimeOffset.UtcNow);
        }

        var exception = Should.Throw<CannotRefundOrderException>(() => order.RefundFor());

        exception.OrderId.ShouldBe(order.Id);
        exception.Message.ShouldBe($"Cannot refund order '{order.Id}' unless it is canceled.");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RefundFor_CanceledButNotPaid_ReturnsNull(bool declined)
    {
        var order = PlacedOrder();
        if (declined)
        {
            order.RecordPayment(Request(order).Charge, new PaymentResult.Declined("Card declined."), DateTimeOffset.UtcNow);
        }
        order.Cancel(DateTimeOffset.UtcNow);

        order.RefundFor().ShouldBeNull();
        order.OwesRefund.ShouldBeFalse();
    }

    [Fact]
    public void RefundFor_OnACanceledPaidOrder_AsksForAttemptOneWithTheAmountAndReferencePaid()
    {
        var order = CanceledPaidOrder();

        var refund = order.RefundFor();

        refund.ShouldBe(new RefundCharge(order.Id, 1, order.Total, "ref-1"));
        refund.IdempotencyKey.ShouldBe($"{order.Id:N}-refund-1");
        order.OwesRefund.ShouldBeTrue();
    }

    [Fact]
    public void RecordRefund_Failed_KeepsTheReasonAndTheNextRefundIsAttemptTwo()
    {
        var order = CanceledPaidOrder();
        var first = order.RefundFor();
        var failedAt = DateTimeOffset.UtcNow;

        order.RecordRefund(first, new RefundResult.Failed("Refund failed."), failedAt);

        var failed = order.GetPendingEvents().Last().ShouldBeOfType<OrderRefundFailed>();
        (failed.Id, failed.Attempt, failed.Amount, failed.Reason, failed.FailedAt)
            .ShouldBe((order.Id, 1, order.Total, "Refund failed.", failedAt));
        order.Payment.ShouldBe(PaymentStatus.RefundFailed);
        order.RefundFailureReason.ShouldBe("Refund failed.");
        order.OwesRefund.ShouldBeTrue();
        var next = order.RefundFor();
        next.Attempt.ShouldBe(2);
        next.IdempotencyKey.ShouldNotBe(first.IdempotencyKey);
    }

    // C-I3. F = the gateway fails the refund, R = it refunds.
    [Theory]
    [InlineData("R")]
    [InlineData("FR")]
    [InlineData("FFR")]
    public void Refund_InAnySequenceOfFailuresAndRetries_RefundsThePaidAmountOnce(string answers)
    {
        var order = CanceledPaidOrder();
        var before = order.GetPendingEvents().Count;
        var now = DateTimeOffset.UtcNow;

        foreach (var answer in answers)
        {
            var refund = order.RefundFor();
            RefundResult result = answer == 'R' ? new RefundResult.Refunded($"refund-{refund.Attempt}") : new RefundResult.Failed("Refund failed.");
            order.RecordRefund(refund, result, now);

            // An answer for an attempt already recorded is refused, whether the order still owes the refund or not.
            Should.Throw<ArgumentException>(() => order.RecordRefund(refund, result, now));
        }

        order.RefundFor().ShouldBeNull();
        order.Payment.ShouldBe(PaymentStatus.Refunded);
        order.RefundFailureReason.ShouldBeNull();
        var appended = order.GetPendingEvents().Skip(before).ToArray();
        appended.OfType<OrderRefunded>().ShouldHaveSingleItem().Amount.ShouldBe(order.PaidAmount);
        order.PaidAmount.ShouldBe(order.Total);
        appended.Select(e => e switch
        {
            OrderRefunded refunded => refunded.Attempt,
            OrderRefundFailed failed => failed.Attempt,
            _ => 0,
        }).ShouldBe(Enumerable.Range(1, answers.Length));
    }

    // C-I4 (narrowed). The gateway may hold money for an unresolved attempt, so its answer is stored before the cancel.
    [Fact]
    public void ACanceledOrder_NeverHoldsAnUnresolvedCharge()
    {
        var order = PlacedOrder();
        var requested = Request(order);
        var before = order.GetPendingEvents().Count;

        Should.Throw<InvalidOperationException>(() => order.Cancel(DateTimeOffset.UtcNow));
        order.GetPendingEvents().Count.ShouldBe(before);
        order.Status.ShouldBe(OrderStatus.Placed);

        order.RecordPayment(requested.Charge, new PaymentResult.Approved("ref-1"), DateTimeOffset.UtcNow);
        order.Cancel(DateTimeOffset.UtcNow);

        order.Status.ShouldBe(OrderStatus.Canceled);
        order.UnresolvedCharge.ShouldBeNull();
        order.RefundFor().ShouldBe(new RefundCharge(order.Id, 1, order.Total, "ref-1"));
        Should.Throw<CannotPayOrderException>(() => Request(order));
        order.UnresolvedCharge.ShouldBeNull();
    }

    // C-I5b.
    [Fact]
    public void CancelAndHandOver_NeverBothHappen()
    {
        var canceled = ReadyOrder();
        canceled.Cancel(DateTimeOffset.UtcNow);
        Should.Throw<CannotHandOverOrderException>(() => canceled.HandOver(DateTimeOffset.UtcNow));
        canceled.Status.ShouldBe(OrderStatus.Canceled);

        var handedOver = ReadyOrder();
        handedOver.HandOver(DateTimeOffset.UtcNow);
        Should.Throw<CannotCancelOrderException>(() => handedOver.Cancel(DateTimeOffset.UtcNow));
        handedOver.Status.ShouldBe(OrderStatus.HandedOver);
    }

    [Theory]
    [InlineData(nameof(OrderStatus.Completed))]
    [InlineData(nameof(OrderStatus.HandedOver))]
    public void RequestRemake_OnACompletedOrHandedOverOrder_RaisesRemakeOneAndPutsItBackToPlaced(string state)
    {
        var order = ReadyOrder();
        if (state == nameof(OrderStatus.HandedOver))
        {
            order.HandOver(DateTimeOffset.UtcNow);
        }

        var paidAmount = order.PaidAmount;
        var before = order.GetPendingEvents().Count;
        var requestedAt = DateTimeOffset.Parse("2026-12-03T10:10:00+00:00");

        order.RequestRemake(requestedAt);

        var remade = order.GetPendingEvents().Skip(before).ShouldHaveSingleItem().ShouldBeOfType<OrderRemakeRequested>();
        remade.Id.ShouldBe(order.Id);
        remade.Remake.ShouldBe(1);
        remade.RequestedAt.ShouldBe(requestedAt);
        order.Status.ShouldBe(OrderStatus.Placed);
        order.Remake.ShouldBe(1);
        order.Payment.ShouldBe(PaymentStatus.Paid);
        order.PaidAmount.ShouldBe(paidAmount);
    }

    // I1.
    [Theory]
    [InlineData(nameof(OrderStatus.New))]
    [InlineData(nameof(OrderStatus.Abandoned))]
    [InlineData(nameof(OrderStatus.Placed))]
    [InlineData(nameof(OrderStatus.Preparing))]
    [InlineData(nameof(OrderStatus.Canceled))]
    public void RequestRemake_BeforeItIsPreparedOrAfterCancel_ThrowsCannotRemakeAndRaisesNothing(string state)
    {
        var order = state switch
        {
            nameof(OrderStatus.New) => CartOrder(),
            nameof(OrderStatus.Abandoned) => CartOrder(),
            nameof(OrderStatus.Canceled) => ReadyOrder(),
            _ => PlacedOrderAt(Enum.Parse<OrderStatus>(state)),
        };
        if (state is nameof(OrderStatus.Abandoned) or nameof(OrderStatus.Canceled))
        {
            order.Cancel(DateTimeOffset.UtcNow);
        }

        order.Status.ToString().ShouldBe(state);
        var before = order.GetPendingEvents().Count;

        var exception = Should.Throw<CannotRemakeOrderException>(() => order.RequestRemake(DateTimeOffset.UtcNow));

        exception.OrderId.ShouldBe(order.Id);
        exception.Message.ShouldBe($"Cannot remake order '{order.Id}' before it is prepared or after it is canceled.");
        order.GetPendingEvents().Count.ShouldBe(before);
        order.Remake.ShouldBe(0);
    }

    [Fact]
    public void RequestRemake_WithDefaultTime_ThrowsArgumentException()
    {
        var order = ReadyOrder();

        Should.Throw<ArgumentException>(() => order.RequestRemake(default));
    }

    // I2.
    [Fact]
    public void RequestRemake_Twice_NumbersTheRemakesOneAndTwo()
    {
        var order = ReadyOrder();

        order.RequestRemake(DateTimeOffset.UtcNow);
        order.Complete(DateTimeOffset.UtcNow, remake: 1);
        order.RequestRemake(DateTimeOffset.UtcNow);

        order.GetPendingEvents().OfType<OrderRemakeRequested>().Select(e => e.Remake).ShouldBe([1, 2]);
        order.Remake.ShouldBe(2);
        order.Status.ShouldBe(OrderStatus.Placed);
    }

    // I3: s = the earlier preparation's start message, c = its completion, in the order and repetition they arrive.
    [Theory]
    [InlineData("s", false)]
    [InlineData("c", false)]
    [InlineData("cs", false)]
    [InlineData("sc", false)]
    [InlineData("s", true)]
    [InlineData("c", true)]
    [InlineData("cs", true)]
    [InlineData("sc", true)]
    public void BaristaProgress_FromAnEarlierPreparation_ChangesNothing(string steps, bool handedOver)
    {
        var order = ReadyOrder();
        if (handedOver)
        {
            order.HandOver(DateTimeOffset.UtcNow);
        }

        order.RequestRemake(DateTimeOffset.UtcNow);
        var before = order.GetPendingEvents().Count;

        foreach (var step in steps)
        {
            Progress(order, char.ToUpperInvariant(step), remake: 0);
        }

        order.GetPendingEvents().Count.ShouldBe(before);
        order.Status.ShouldBe(OrderStatus.Placed);
    }

    // I4: s/c = the original preparation's start and completion (remake 0), R = the cashier's remake request, S/C = the
    // remake's start and completion (remake 1), in the order and repetition they arrive.
    [Theory]
    [InlineData("cR")]
    [InlineData("cRsc")]
    [InlineData("cRSsC")]
    [InlineData("cRCcS")]
    [InlineData("scRccssC")]
    [InlineData("cRsS")]
    [InlineData("cRCC")]
    [InlineData("cRcSsCc")]
    public void BaristaProgress_AcrossARemake_InAnyOrderAndRepetition_EndsAtTheLatestRemakesFurthestStep(string deliveries)
    {
        var order = PlacedOrder();
        var afterRemake = -1;

        foreach (var delivery in deliveries)
        {
            if (delivery == 'R')
            {
                order.RequestRemake(DateTimeOffset.UtcNow);
                afterRemake = order.GetPendingEvents().Count;
            }
            else
            {
                Progress(order, char.ToUpperInvariant(delivery), remake: char.IsUpper(delivery) ? 1 : 0);
            }
        }

        var remakeSteps = deliveries[(deliveries.IndexOf('R') + 1)..];
        order.Status.ShouldBe(remakeSteps.Contains('C') ? OrderStatus.Completed
            : remakeSteps.Contains('S') ? OrderStatus.Preparing
            : OrderStatus.Placed);
        var appended = order.GetPendingEvents().Skip(afterRemake).ToArray();
        appended.OfType<OrderPreparationStarted>().Count().ShouldBeLessThanOrEqualTo(1);
        appended.OfType<OrderCompleted>().Count().ShouldBeLessThanOrEqualTo(1);
        appended.SkipWhile(e => e is not OrderCompleted).Skip(1).ShouldBeEmpty();
    }

    // I6.
    [Fact]
    public void Remake_NeverRequestsAChargeAgain()
    {
        var order = ReadyOrder();
        var paidAmount = order.PaidAmount;
        order.RequestRemake(DateTimeOffset.UtcNow);
        var afterRemake = order.GetPendingEvents().Count;

        Request(order).ShouldBeNull();

        order.GetPendingEvents().Skip(afterRemake).OfType<OrderChargeRequested>().ShouldBeEmpty();
        order.Payment.ShouldBe(PaymentStatus.Paid);
        order.PaidAmount.ShouldBe(paidAmount);
    }

    // I7.
    [Fact]
    public void Refund_AfterAnyNumberOfRemakes_RefundsThePaidAmountOnce()
    {
        var order = PlacedOrder();
        Pay(order, DateTimeOffset.UtcNow);
        order.Complete(DateTimeOffset.UtcNow, remake: 0);
        order.RequestRemake(DateTimeOffset.UtcNow);
        order.Complete(DateTimeOffset.UtcNow, remake: 1);
        order.RequestRemake(DateTimeOffset.UtcNow);
        order.Cancel(DateTimeOffset.UtcNow);

        var refund = order.RefundFor();

        refund.ShouldBe(new RefundCharge(order.Id, 1, order.Total, "ref-1"));
        order.PaidAmount.ShouldBe(order.Total);
        order.RecordRefund(refund, new RefundResult.Refunded("refund-1"), DateTimeOffset.UtcNow);
        order.RefundFor().ShouldBeNull();
        order.GetPendingEvents().OfType<OrderRefunded>().ShouldHaveSingleItem();
    }

    // I8.
    [Fact]
    public void RemakeAndCancel_InEitherOrder_EndCanceled()
    {
        var remadeFirst = ReadyOrder();
        remadeFirst.RequestRemake(DateTimeOffset.UtcNow);
        remadeFirst.Cancel(DateTimeOffset.UtcNow);
        var afterCancel = remadeFirst.GetPendingEvents().Count;
        remadeFirst.StartPreparation(DateTimeOffset.UtcNow, remake: 1);
        remadeFirst.Complete(DateTimeOffset.UtcNow, remake: 1);
        remadeFirst.Status.ShouldBe(OrderStatus.Canceled);
        remadeFirst.GetPendingEvents().OfType<OrderCanceled>().ShouldHaveSingleItem();
        remadeFirst.GetPendingEvents().Count.ShouldBe(afterCancel);

        var canceledFirst = ReadyOrder();
        canceledFirst.Cancel(DateTimeOffset.UtcNow);
        var before = canceledFirst.GetPendingEvents().Count;
        Should.Throw<CannotRemakeOrderException>(() => canceledFirst.RequestRemake(DateTimeOffset.UtcNow));
        canceledFirst.Status.ShouldBe(OrderStatus.Canceled);
        canceledFirst.GetPendingEvents().Count.ShouldBe(before);
    }

    // I9.
    [Fact]
    public void HandOver_AfterARemake_WaitsUntilTheRemakeIsCompleted()
    {
        var order = ReadyOrder();
        order.RequestRemake(DateTimeOffset.UtcNow);
        var before = order.GetPendingEvents().Count;

        Should.Throw<CannotHandOverOrderException>(() => order.HandOver(DateTimeOffset.UtcNow));
        order.GetPendingEvents().Count.ShouldBe(before);

        order.Complete(DateTimeOffset.UtcNow, remake: 1);
        order.HandOver(DateTimeOffset.UtcNow);

        order.GetPendingEvents().Last().ShouldBeOfType<OrderHandedOver>();
        order.Status.ShouldBe(OrderStatus.HandedOver);
    }

    // D1: compensation after a failed retry. A handed-over order that was remade is no longer handed over.
    [Fact]
    public void Cancel_AfterARemakeOfAHandedOverOrder_CancelsAndOwesTheRefund()
    {
        var order = ReadyOrder();
        order.HandOver(DateTimeOffset.UtcNow);
        order.RequestRemake(DateTimeOffset.UtcNow);

        order.Cancel(DateTimeOffset.UtcNow);

        order.Status.ShouldBe(OrderStatus.Canceled);
        order.OwesRefund.ShouldBeTrue();
    }

    private const string ApprovingToken = "tok_approve";

    // S = Barista's start message, C = its completion message, for the given remake.
    private static void Progress(Order order, char step, int remake)
    {
        if (step == 'S')
        {
            order.StartPreparation(DateTimeOffset.UtcNow, remake);
        }
        else
        {
            order.Complete(DateTimeOffset.UtcNow, remake);
        }
    }

    private static RequestedCharge Request(Order order, string token = ApprovingToken) =>
        order.RequestCharge(new PaymentToken(token), DateTimeOffset.UtcNow);

    private static void Pay(Order order, DateTimeOffset at) =>
        order.RecordPayment(Request(order).Charge, new PaymentResult.Approved("ref-1"), at);

    private static Order PlacedOrderAt(OrderStatus status)
    {
        var order = PlacedOrder();
        if (status == OrderStatus.Preparing)
        {
            order.StartPreparation(DateTimeOffset.UtcNow, remake: 0);
        }
        else if (status == OrderStatus.Completed)
        {
            order.Complete(DateTimeOffset.UtcNow, remake: 0);
        }

        return order;
    }

    private static Order CartOrder()
    {
        var order = new Order(Guid.NewGuid(), "cashier-1", DateTimeOffset.UtcNow);
        order.AddItem(new OrderItem(Guid.NewGuid(), "Latte", 1, 4m));
        return order;
    }

    private static Order PlacedOrder()
    {
        var order = CartOrder();
        order.PlaceOrder(new Customer("John Doe"), DateTimeOffset.UtcNow);
        return order;
    }

    // Completed and paid: what Pickup hands over.
    private static Order ReadyOrder()
    {
        var order = PlacedOrderAt(OrderStatus.Completed);
        Pay(order, DateTimeOffset.UtcNow);
        return order;
    }

    private static Order CanceledPaidOrder()
    {
        var order = PlacedOrder();
        Pay(order, DateTimeOffset.UtcNow);
        order.Cancel(DateTimeOffset.UtcNow);
        return order;
    }
}
