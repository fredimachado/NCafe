using NCafe.Cashier.Domain.Events;
using NCafe.Cashier.Domain.Payments;
using NCafe.Cashier.Domain.Projections;
using NCafe.Cashier.Domain.ReadModels;
using NCafe.Cashier.Domain.ValueObjects;
using NCafe.Core.Domain;
using System.Text.Json;
using OrderEntity = NCafe.Cashier.Domain.Entities.Order;

namespace NCafe.Cashier.Domain.Tests.Projections;

public class OrderProjectionTests
{
    private static readonly DateTimeOffset PlacedAt = new(2026, 12, 3, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void AnOrder_IsInTheViewOnlyOnceItIsPlaced()
    {
        var projection = CreateReplay();
        var latte = Guid.NewGuid();
        var mocha = Guid.NewGuid();
        var order = new OrderEntity(Guid.NewGuid(), "cashier-1", PlacedAt.AddMinutes(-1));
        order.AddItem(new OrderItem(latte, "Latte", 2, 4m));
        order.AddItem(new OrderItem(mocha, "Mocha", 1, 5m));
        order.RemoveItem(mocha, 1);
        order.AddItem(new OrderItem(mocha, "Mocha", 1, 5m));
        projection.Apply(order.GetPendingEvents());
        projection.Models.ShouldBeEmpty();

        order.PlaceOrder(new Customer("Ana"), PlacedAt);
        projection.Apply(order.GetPendingEvents().TakeLast(1));

        var model = projection.Models.Values.ShouldHaveSingleItem();
        model.Id.ShouldBe(order.Id);
        model.CustomerName.ShouldBe("Ana");
        model.Items.Select(item => (item.ProductId, item.Name, item.Quantity, item.UnitPrice))
            .ShouldBe([(latte, "Latte", 2, 4m), (mocha, "Mocha", 1, 5m)]);
        model.Status.ShouldBe(OrderStatus.Placed);
        model.PlacedAt.ShouldBe(PlacedAt);
        model.Total.ShouldBe(order.Total);
        model.Total.ShouldBe(13m);
    }

    [Fact]
    public void StartingPreparation_MovesTheOrderToPreparing()
    {
        var projection = CreateReplay();
        var order = PlacedOrder();
        order.StartPreparation(PlacedAt.AddMinutes(1), remake: 0);

        projection.Apply(order.GetPendingEvents());

        projection.Models.Values.ShouldHaveSingleItem().Status.ShouldBe(OrderStatus.Preparing);
    }

    [Fact]
    public void CompletingAfterStart_MovesTheOrderToCompleted()
    {
        var projection = CreateReplay();
        var order = PlacedOrder();
        order.StartPreparation(PlacedAt.AddMinutes(1), remake: 0);
        order.Complete(PlacedAt.AddMinutes(2), remake: 0);

        projection.Apply(order.GetPendingEvents());

        projection.Models.Values.ShouldHaveSingleItem().Status.ShouldBe(OrderStatus.Completed);
    }

    [Fact]
    public void CompletingWithoutStart_MovesPlacedToCompleted()
    {
        var projection = CreateReplay();
        var order = PlacedOrder();
        order.Complete(PlacedAt.AddMinutes(2), remake: 0);

        projection.Apply(order.GetPendingEvents());

        projection.Models.Values.ShouldHaveSingleItem().Status.ShouldBe(OrderStatus.Completed);
    }

    [Fact]
    public void Completing_RecordsWhenTheOrderWasCompleted()
    {
        var projection = CreateReplay();
        var order = PlacedOrder();
        projection.Apply(order.GetPendingEvents());
        projection.Models.Values.ShouldHaveSingleItem().CompletedAt.ShouldBeNull();

        order.StartPreparation(PlacedAt.AddMinutes(1), remake: 0);
        projection.Apply(order.GetPendingEvents().TakeLast(1));
        projection.Models.Values.ShouldHaveSingleItem().CompletedAt.ShouldBeNull();

        var completedAt = PlacedAt.AddMinutes(2);
        order.Complete(completedAt, remake: 0);
        projection.Apply(order.GetPendingEvents().TakeLast(1));

        projection.Models.Values.ShouldHaveSingleItem().CompletedAt.ShouldBe(completedAt);
    }

    [Fact]
    public void HandingOver_MovesTheOrderToHandedOver()
    {
        var projection = CreateReplay();
        var order = PlacedOrder();
        var completedAt = PlacedAt.AddMinutes(2);
        order.Complete(completedAt, remake: 0);
        order.RecordPayment(order.RequestCharge(new PaymentToken("tok_approve"), completedAt).Charge, new PaymentResult.Approved("ref-1"), completedAt);
        order.HandOver(completedAt.AddMinutes(1));

        projection.Apply(order.GetPendingEvents());

        var model = projection.Models.Values.ShouldHaveSingleItem();
        model.Status.ShouldBe(OrderStatus.HandedOver);
        model.CompletedAt.ShouldBe(completedAt);
    }

    [Fact]
    public void EveryOrderEventAfterTheCart_IsProjected()
    {
        var projection = CreateReplay();
        // A new order event belongs in the projection or in this list of cart events.
        Type[] cartEvents = [typeof(OrderCreated), typeof(OrderItemAdded), typeof(OrderItemRemoved), typeof(OrderAbandoned)];
        var expected = typeof(OrderPlaced).Assembly.GetTypes()
            .Where(type => !type.IsAbstract && type.IsSubclassOf(typeof(Event)))
            .Except(cartEvents)
            .OrderBy(type => type.Name);

        projection.MappedEvents.OrderBy(type => type.Name).ShouldBe(expected);
    }

    [Theory]
    [InlineData("Preparing")]
    [InlineData("HandedOver")]
    [InlineData("Canceled")]
    public void Status_IsStoredAndReadByName(string name)
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);

        var order = JsonSerializer.Deserialize<Order>($$"""{"status":"{{name}}"}""", options);
        order.Status.ToString().ShouldBe(name);
        var json = JsonSerializer.Serialize(order, options);

        using var document = JsonDocument.Parse(json);
        var status = document.RootElement.GetProperty("status");
        status.ValueKind.ShouldBe(JsonValueKind.String);
        status.GetString().ShouldBe(name);
    }

    [Fact]
    public void PlacingAnOrder_UsesTheTotalCarriedByTheEvent()
    {
        var projection = CreateReplay();
        // Give the snapshot a distinct total so a recomputation would fail this test.
        var placed = new OrderPlaced(Guid.NewGuid(), new Customer("Ana"), PlacedAt,
            [new OrderPlacedItem(Guid.NewGuid(), "Latte", 2, 4m)], 7m);

        projection.Apply([placed]);

        projection.Models.Values.ShouldHaveSingleItem().Total.ShouldBe(7m);
    }

    [Fact]
    public void APlacedOrder_IsUnpaidInTheView()
    {
        var projection = CreateReplay();

        projection.Apply(PlacedOrder().GetPendingEvents());

        var model = projection.Models.Values.ShouldHaveSingleItem();
        model.Payment.ShouldBe(PaymentStatus.Unpaid);
        model.PaidAt.ShouldBeNull();
        model.PaymentDeclineReason.ShouldBeNull();
    }

    [Fact]
    public void Paying_MarksTheViewPaidWithItsTime()
    {
        var projection = CreateReplay();
        var order = PlacedOrder();
        var paidAt = PlacedAt.AddMinutes(1);
        projection.Apply(order.GetPendingEvents());

        projection.Apply([new OrderPaid(order.Id, 1, order.Total, "payment-1", paidAt)]);

        var model = projection.Models.Values.ShouldHaveSingleItem();
        model.Payment.ShouldBe(PaymentStatus.Paid);
        model.PaidAt.ShouldBe(paidAt);
        model.PaymentDeclineReason.ShouldBeNull();
        model.Status.ShouldBe(OrderStatus.Placed);
    }

    [Fact]
    public void ADeclineThenAPayment_EndsPaidWithoutAReason()
    {
        var projection = CreateReplay();
        var order = PlacedOrder();
        var paidAt = PlacedAt.AddMinutes(2);
        projection.Apply(order.GetPendingEvents());

        projection.Apply([new OrderPaymentDeclined(order.Id, 1, order.Total, "Card declined.", PlacedAt.AddMinutes(1))]);

        var declined = projection.Models.Values.ShouldHaveSingleItem();
        declined.Payment.ShouldBe(PaymentStatus.Declined);
        declined.PaymentDeclineReason.ShouldBe("Card declined.");
        declined.PaidAt.ShouldBeNull();

        projection.Apply([new OrderPaid(order.Id, 2, order.Total, "payment-2", paidAt)]);

        var paid = projection.Models.Values.ShouldHaveSingleItem();
        paid.Payment.ShouldBe(PaymentStatus.Paid);
        paid.PaidAt.ShouldBe(paidAt);
        paid.PaymentDeclineReason.ShouldBeNull();
    }

    [Theory]
    [InlineData("Declined")]
    [InlineData("Paid")]
    [InlineData("RefundFailed")]
    [InlineData("Refunded")]
    public void Payment_IsStoredAndReadByName(string name)
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var json = JsonSerializer.Serialize(new Order { Payment = Enum.Parse<PaymentStatus>(name) }, options);

        using var document = JsonDocument.Parse(json);
        var payment = document.RootElement.GetProperty("payment");
        payment.ValueKind.ShouldBe(JsonValueKind.String);
        payment.GetString().ShouldBe(name);
        JsonSerializer.Deserialize<Order>(json, options).Payment.ToString().ShouldBe(name);
    }

    [Fact]
    public void Canceling_MarksTheViewCanceledWithItsTime()
    {
        var projection = CreateReplay();
        var order = PlacedOrder();
        var canceledAt = PlacedAt.AddMinutes(3);
        projection.Apply(order.GetPendingEvents());
        projection.Models.Values.ShouldHaveSingleItem().CanceledAt.ShouldBeNull();

        projection.Apply([new OrderCanceled(order.Id, canceledAt)]);

        var model = projection.Models.Values.ShouldHaveSingleItem();
        model.Status.ShouldBe(OrderStatus.Canceled);
        model.CanceledAt.ShouldBe(canceledAt);
        model.Payment.ShouldBe(PaymentStatus.Unpaid);
    }

    [Fact]
    public void Refunding_MarksTheViewRefunded()
    {
        var projection = CreateReplay();
        var order = PlacedOrder();
        projection.Apply(order.GetPendingEvents());
        projection.Apply([
            new OrderPaid(order.Id, 1, order.Total, "payment-1", PlacedAt.AddMinutes(1)),
            new OrderCanceled(order.Id, PlacedAt.AddMinutes(2)),
        ]);

        projection.Apply([new OrderRefunded(order.Id, 1, order.Total, "refund-1", PlacedAt.AddMinutes(3))]);

        var model = projection.Models.Values.ShouldHaveSingleItem();
        model.Payment.ShouldBe(PaymentStatus.Refunded);
        model.RefundFailureReason.ShouldBeNull();
        model.Status.ShouldBe(OrderStatus.Canceled);
    }

    [Fact]
    public void AFailedRefundThenARefund_EndsRefundedWithoutAReason()
    {
        var projection = CreateReplay();
        var order = PlacedOrder();
        projection.Apply(order.GetPendingEvents());
        projection.Apply([
            new OrderPaid(order.Id, 1, order.Total, "payment-1", PlacedAt.AddMinutes(1)),
            new OrderCanceled(order.Id, PlacedAt.AddMinutes(2)),
        ]);

        projection.Apply([new OrderRefundFailed(order.Id, 1, order.Total, "Refund failed.", PlacedAt.AddMinutes(3))]);

        var failed = projection.Models.Values.ShouldHaveSingleItem();
        failed.Payment.ShouldBe(PaymentStatus.RefundFailed);
        failed.RefundFailureReason.ShouldBe("Refund failed.");

        projection.Apply([new OrderRefunded(order.Id, 2, order.Total, "refund-2", PlacedAt.AddMinutes(4))]);

        var refunded = projection.Models.Values.ShouldHaveSingleItem();
        refunded.Payment.ShouldBe(PaymentStatus.Refunded);
        refunded.RefundFailureReason.ShouldBeNull();
    }

    // The mapping itself is pinned by EveryOrderEventAfterTheCart_IsProjected: a mapped event is what moves the view's
    // version in EventStoreProjectionService. This pins that the request changes no field the screen shows.
    [Fact]
    public void AChargeRequest_ChangesNoField()
    {
        var projection = CreateReplay();
        var order = PlacedOrder();
        projection.Apply(order.GetPendingEvents());
        var placed = JsonSerializer.Serialize(projection.Models.Values.ShouldHaveSingleItem());

        order.RequestCharge(new PaymentToken("tok_approve"), PlacedAt.AddMinutes(1));
        projection.Apply(order.GetPendingEvents().TakeLast(1));

        JsonSerializer.Serialize(projection.Models.Values.ShouldHaveSingleItem()).ShouldBe(placed);
    }

    [Fact]
    public void Remaking_PutsTheViewBackToPlacedWithItsRemakeAndNoCompletionTime()
    {
        var projection = CreateReplay();
        var order = PlacedOrder();
        order.Complete(PlacedAt.AddMinutes(2), remake: 0);
        projection.Apply(order.GetPendingEvents());

        order.RequestRemake(PlacedAt.AddMinutes(3));
        projection.Apply(order.GetPendingEvents().TakeLast(1));

        var model = projection.Models.Values.ShouldHaveSingleItem();
        model.Status.ShouldBe(OrderStatus.Placed);
        model.Remake.ShouldBe(1);
        model.CompletedAt.ShouldBeNull();
    }

    [Fact]
    public void CompletingARemake_RecordsTheNewCompletionTime()
    {
        var projection = CreateReplay();
        var order = PlacedOrder();
        order.Complete(PlacedAt.AddMinutes(2), remake: 0);
        order.RequestRemake(PlacedAt.AddMinutes(3));
        var completedAgainAt = PlacedAt.AddMinutes(6);
        order.Complete(completedAgainAt, remake: 1);

        projection.Apply(order.GetPendingEvents());

        var model = projection.Models.Values.ShouldHaveSingleItem();
        model.Status.ShouldBe(OrderStatus.Completed);
        model.Remake.ShouldBe(1);
        model.CompletedAt.ShouldBe(completedAgainAt);
    }

    private static ProjectionReplay<Order> CreateReplay()
    {
        var projection = new ProjectionReplay<Order>();
        OrderProjection.Register(projection);
        return projection;
    }

    private static OrderEntity PlacedOrder()
    {
        var order = new OrderEntity(Guid.NewGuid(), "cashier-1", PlacedAt.AddMinutes(-1));
        order.AddItem(new OrderItem(Guid.NewGuid(), "Latte", 1, 4m));
        order.PlaceOrder(new Customer("Ana"), PlacedAt);
        return order;
    }
}
