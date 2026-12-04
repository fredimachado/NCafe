using NCafe.Cashier.Domain.Entities;
using NCafe.Cashier.Domain.Events;
using NCafe.Cashier.Domain.Messages;
using NCafe.Cashier.Domain.ValueObjects;
using NCafe.Core.Domain;
using NCafe.Core.MessageBus;
using System.Text.Json;

namespace NCafe.Cashier.Domain.Tests.Messages;

public class CashierOutboxMapperTests
{
    private readonly CashierOutboxMapper _sut = new();

    [Fact]
    public void PlacedOrder_RoundTripsThroughJson_MapsToOrderPlacedMessage()
    {
        // Arrange
        var latte = Guid.NewGuid();
        var mocha = Guid.NewGuid();
        var order = new Order(Guid.NewGuid(), "cashier-1", DateTimeOffset.UtcNow);
        order.AddItem(new Domain.ValueObjects.OrderItem(latte, "Latte", 2, 4m));
        order.AddItem(new Domain.ValueObjects.OrderItem(mocha, "Mocha", 1, 5m));
        order.PlaceOrder(new Customer("John Doe"), DateTimeOffset.UtcNow);
        var placed = order.GetPendingEvents().Last().ShouldBeOfType<OrderPlaced>();

        // Act
        var mapping = _sut.Map(RoundTrip(placed));

        // Assert
        var message = mapping.ShouldBeOfType<OutboxMapping.Publish>().Message.ShouldBeOfType<OrderPlacedMessage>();
        message.Id.ShouldBe(order.Id);
        message.CustomerName.ShouldBe("John Doe");
        message.OrderItems.ShouldBe(
        [
            new Domain.Messages.OrderItem(latte, "Latte", 2, 4m),
            new Domain.Messages.OrderItem(mocha, "Mocha", 1, 5m),
        ]);
    }

    [Fact]
    public void CanceledOrder_RoundTripsThroughJson_MapsToOrderCanceledMessage()
    {
        // Arrange
        var order = new Order(Guid.NewGuid(), "cashier-1", DateTimeOffset.UtcNow);
        order.AddItem(new Domain.ValueObjects.OrderItem(Guid.NewGuid(), "Latte", 1, 4m));
        order.PlaceOrder(new Customer("John Doe"), DateTimeOffset.UtcNow);
        var canceledAt = DateTimeOffset.Parse("2026-12-03T10:05:00+00:00");
        order.Cancel(canceledAt);
        var canceled = order.GetPendingEvents().Last().ShouldBeOfType<OrderCanceled>();

        // Act
        var mapping = _sut.Map(RoundTrip(canceled));

        // Assert
        var message = mapping.ShouldBeOfType<OutboxMapping.Publish>().Message.ShouldBeOfType<OrderCanceledMessage>();
        message.Id.ShouldBe(order.Id);
        message.CanceledAt.ShouldBe(canceledAt);
        message.CanceledAt.Offset.ShouldBe(canceledAt.Offset);
    }

    [Fact]
    public void RemakeRequest_RoundTripsThroughJson_MapsToOrderRemakeRequestedMessage()
    {
        // Arrange
        var order = new Order(Guid.NewGuid(), "cashier-1", DateTimeOffset.UtcNow);
        order.AddItem(new Domain.ValueObjects.OrderItem(Guid.NewGuid(), "Latte", 1, 4m));
        order.PlaceOrder(new Customer("John Doe"), DateTimeOffset.UtcNow);
        order.Complete(DateTimeOffset.UtcNow, remake: 0);
        var requestedAt = DateTimeOffset.Parse("2026-12-03T10:10:00+02:00");
        order.RequestRemake(requestedAt);
        var remade = order.GetPendingEvents().Last().ShouldBeOfType<OrderRemakeRequested>();

        // Act
        var mapping = _sut.Map(RoundTrip(remade));

        // Assert
        var message = mapping.ShouldBeOfType<OutboxMapping.Publish>().Message.ShouldBeOfType<OrderRemakeRequestedMessage>();
        message.Id.ShouldBe(order.Id);
        message.Remake.ShouldBe(1);
        message.RequestedAt.ShouldBe(requestedAt);
        message.RequestedAt.Offset.ShouldBe(requestedAt.Offset);
    }

    [Fact]
    public void LegacyOrderPlacedJson_IsSkipped()
    {
        // Arrange: an OrderPlaced stored before the event carried its items.
        var json = $$"""{"Customer":{"Name":"John Doe"},"PlacedAt":"2026-01-01T10:00:00+00:00","Id":"{{Guid.NewGuid()}}","Version":3}""";
        // Deserialized as EventExtensions.AsAggregateEvent does (default JsonSerializerOptions).
        var legacy = (Event)JsonSerializer.Deserialize(json, typeof(OrderPlaced));

        // Act
        var mapping = _sut.Map(legacy);

        // Assert
        mapping.ShouldBeOfType<OutboxMapping.Skip>();
    }

    public static TheoryData<Event> CashierOnlyEvents => new()
    {
        new OrderCreated(Guid.NewGuid(), "cashier-1", DateTimeOffset.UtcNow),
        new OrderItemAdded(Guid.NewGuid(), Guid.NewGuid(), 1, "Latte", 4m),
        new OrderItemRemoved(Guid.NewGuid(), Guid.NewGuid(), 1),
        // Barista's progress, recorded on Cashier's order: never published back.
        new OrderPreparationStarted(Guid.NewGuid(), DateTimeOffset.UtcNow),
        new OrderCompleted(Guid.NewGuid(), DateTimeOffset.UtcNow),
        // The hand-over belongs to Cashier and never crosses services.
        new OrderHandedOver(Guid.NewGuid(), DateTimeOffset.UtcNow),
        new OrderPaid(Guid.NewGuid(), 1, 4m, "payment-1", DateTimeOffset.UtcNow),
        new OrderPaymentDeclined(Guid.NewGuid(), 1, 4m, "Card declined.", DateTimeOffset.UtcNow),
        // An abandoned cart, a charge request and a refund never leave Cashier.
        new OrderAbandoned(Guid.NewGuid(), DateTimeOffset.UtcNow),
        new OrderChargeRequested(Guid.NewGuid(), 1, 4m, "tok_approve", DateTimeOffset.UtcNow),
        new OrderRefunded(Guid.NewGuid(), 1, 4m, "refund-1", DateTimeOffset.UtcNow),
        new OrderRefundFailed(Guid.NewGuid(), 1, 4m, "Refund failed.", DateTimeOffset.UtcNow),
    };

    [Theory]
    [MemberData(nameof(CashierOnlyEvents))]
    public void CashierOnlyEvents_AreNeverPublished(Event @event)
    {
        _sut.Map(@event).ShouldBeOfType<OutboxMapping.Ignore>();
    }

    [Fact]
    public void ProgressEvents_RoundTripThroughJson()
    {
        // Arrange
        var id = Guid.NewGuid();
        var startedAt = DateTimeOffset.Parse("2026-12-03T10:00:00+01:00");
        var completedAt = DateTimeOffset.Parse("2026-12-03T10:05:00+01:00");
        var handedOverAt = DateTimeOffset.Parse("2026-12-03T10:06:00+01:00");

        // Act
        var started = RoundTrip(new OrderPreparationStarted(id, startedAt)).ShouldBeOfType<OrderPreparationStarted>();
        var completed = RoundTrip(new OrderCompleted(id, completedAt)).ShouldBeOfType<OrderCompleted>();
        var handedOver = RoundTrip(new OrderHandedOver(id, handedOverAt)).ShouldBeOfType<OrderHandedOver>();

        // Assert
        started.Id.ShouldBe(id);
        started.StartedAt.ShouldBe(startedAt);
        started.StartedAt.Offset.ShouldBe(startedAt.Offset);
        completed.Id.ShouldBe(id);
        completed.CompletedAt.ShouldBe(completedAt);
        completed.CompletedAt.Offset.ShouldBe(completedAt.Offset);
        handedOver.Id.ShouldBe(id);
        handedOver.HandedOverAt.ShouldBe(handedOverAt);
        handedOver.HandedOverAt.Offset.ShouldBe(handedOverAt.Offset);
    }

    [Fact]
    public void PaymentEvents_RoundTripThroughJson()
    {
        var id = Guid.NewGuid();
        var paidAt = DateTimeOffset.Parse("2026-12-03T10:06:00+01:00");
        var declinedAt = paidAt.AddMinutes(-1);

        var paid = RoundTrip(new OrderPaid(id, 2, 8.50m, "payment-2", paidAt)).ShouldBeOfType<OrderPaid>();
        var declined = RoundTrip(new OrderPaymentDeclined(id, 1, 8.50m, "Card declined.", declinedAt))
            .ShouldBeOfType<OrderPaymentDeclined>();

        (paid.Id, paid.Attempt, paid.Amount, paid.Reference, paid.PaidAt, paid.PaidAt.Offset)
            .ShouldBe((id, 2, 8.50m, "payment-2", paidAt, paidAt.Offset));
        (declined.Id, declined.Attempt, declined.Amount, declined.Reason, declined.DeclinedAt, declined.DeclinedAt.Offset)
            .ShouldBe((id, 1, 8.50m, "Card declined.", declinedAt, declinedAt.Offset));
    }

    [Fact]
    public void CancelChargeAndRefundEvents_RoundTripThroughJson()
    {
        var id = Guid.NewGuid();
        var at = DateTimeOffset.Parse("2026-12-03T10:06:00+01:00");

        var abandoned = RoundTrip(new OrderAbandoned(id, at)).ShouldBeOfType<OrderAbandoned>();
        var canceled = RoundTrip(new OrderCanceled(id, at)).ShouldBeOfType<OrderCanceled>();
        var requested = RoundTrip(new OrderChargeRequested(id, 2, 8.50m, "tok_approve", at)).ShouldBeOfType<OrderChargeRequested>();
        var refunded = RoundTrip(new OrderRefunded(id, 2, 8.50m, "refund-2", at)).ShouldBeOfType<OrderRefunded>();
        var failed = RoundTrip(new OrderRefundFailed(id, 1, 8.50m, "Refund failed.", at)).ShouldBeOfType<OrderRefundFailed>();

        (abandoned.Id, abandoned.AbandonedAt, abandoned.AbandonedAt.Offset).ShouldBe((id, at, at.Offset));
        (canceled.Id, canceled.CanceledAt, canceled.CanceledAt.Offset).ShouldBe((id, at, at.Offset));
        (requested.Id, requested.Attempt, requested.Amount, requested.PaymentToken, requested.RequestedAt, requested.RequestedAt.Offset)
            .ShouldBe((id, 2, 8.50m, "tok_approve", at, at.Offset));
        (refunded.Id, refunded.Attempt, refunded.Amount, refunded.Reference, refunded.RefundedAt, refunded.RefundedAt.Offset)
            .ShouldBe((id, 2, 8.50m, "refund-2", at, at.Offset));
        (failed.Id, failed.Attempt, failed.Amount, failed.Reason, failed.FailedAt, failed.FailedAt.Offset)
            .ShouldBe((id, 1, 8.50m, "Refund failed.", at, at.Offset));
    }

    // Serializes and deserializes as EventExtensions.AsEventData and AsAggregateEvent do (default JsonSerializerOptions).
    private static Event RoundTrip(Event @event)
    {
        var data = JsonSerializer.SerializeToUtf8Bytes(@event, @event.GetType());
        return (Event)JsonSerializer.Deserialize(data, @event.GetType());
    }
}
