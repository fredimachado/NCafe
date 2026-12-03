using NCafe.Barista.Domain.Entities;
using NCafe.Barista.Domain.Events;
using NCafe.Barista.Domain.Messages;
using NCafe.Core.Domain;
using NCafe.Core.MessageBus;
using System.Text.Json;

namespace NCafe.Barista.Domain.Tests.Messages;

public class BaristaOutboxMapperTests
{
    private readonly BaristaOutboxMapper _sut = new();

    [Fact]
    public void CompletedOrder_RoundTripsThroughJson_MapsToOrderPreparedMessage()
    {
        // Arrange
        var order = NewOrder();
        order.CompletePreparation();
        var prepared = order.GetPendingEvents().Last().ShouldBeOfType<OrderPrepared>();

        // Act
        var mapping = _sut.Map(RoundTrip(prepared));

        // Assert
        mapping.ShouldBeOfType<OutboxMapping.Publish>().Message
            .ShouldBe(new OrderPreparedMessage(order.Id, prepared.OrderPreparedAt));
    }

    [Fact]
    public void StartedOrder_RoundTripsThroughJson_MapsToOrderPreparationStartedMessage()
    {
        // Arrange
        var order = NewOrder();
        order.StartPreparation();
        var started = order.GetPendingEvents().Last().ShouldBeOfType<OrderPreparationStarted>();

        // Act
        var mapping = _sut.Map(RoundTrip(started));

        // Assert
        mapping.ShouldBeOfType<OutboxMapping.Publish>().Message
            .ShouldBe(new OrderPreparationStartedMessage(order.Id, started.PreparationStartedAt));
    }

    [Fact]
    public void PlacedOrder_IsIgnored()
    {
        // Arrange: Barista's OrderPlaced is Cashier's fact received from the bus.
        var placed = NewOrder().GetPendingEvents().Single().ShouldBeOfType<OrderPlaced>();

        // Act
        var mapping = _sut.Map(RoundTrip(placed));

        // Assert
        mapping.ShouldBeOfType<OutboxMapping.Ignore>();
    }

    [Fact]
    public void CancelEvents_AreIgnored()
    {
        var id = Guid.NewGuid();
        var canceledAt = DateTimeOffset.UnixEpoch;

        _sut.Map(RoundTrip(new OrderCanceled(id, canceledAt))).ShouldBeOfType<OutboxMapping.Ignore>();
        _sut.Map(RoundTrip(new OrderCanceledBeforePlaced(id, canceledAt))).ShouldBeOfType<OutboxMapping.Ignore>();
    }

    [Fact]
    public void OtherEvents_AreIgnored()
    {
        _sut.Map(new OtherEvent()).ShouldBeOfType<OutboxMapping.Ignore>();
    }

    private sealed record OtherEvent : Event;

    private static BaristaOrder NewOrder() =>
        new(Guid.NewGuid(), [new ValueObjects.OrderItem(Guid.NewGuid(), "Latte", 1, 4m)], "John Doe");

    // Serializes and deserializes as EventExtensions.AsEventData and AsAggregateEvent do (default JsonSerializerOptions).
    private static Event RoundTrip(Event @event)
    {
        var data = JsonSerializer.SerializeToUtf8Bytes(@event, @event.GetType());
        return (Event)JsonSerializer.Deserialize(data, @event.GetType());
    }
}
