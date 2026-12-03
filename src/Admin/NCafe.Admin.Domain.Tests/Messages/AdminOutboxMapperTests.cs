using NCafe.Admin.Domain.Entities;
using NCafe.Admin.Domain.Events;
using NCafe.Admin.Domain.Messages;
using NCafe.Core.Domain;
using NCafe.Core.MessageBus;
using System.Text.Json;

namespace NCafe.Admin.Domain.Tests.Messages;

public class AdminOutboxMapperTests
{
    private readonly AdminOutboxMapper _sut = new();

    [Fact]
    public void CreatedProduct_RoundTripsThroughJson_MapsToProductCreatedMessage()
    {
        // Arrange
        var id = Guid.NewGuid();
        var product = new Product(id, "Latte", "Espresso and steamed milk", 3.5m);
        var created = product.GetPendingEvents().Single().ShouldBeOfType<ProductCreated>();

        // Act
        var mapping = _sut.Map(RoundTrip(created));

        // Assert
        mapping.ShouldBeOfType<OutboxMapping.Publish>().Message
               .ShouldBe(new ProductCreatedMessage(id, "Latte", "Espresso and steamed milk", 3.5m, 0));
    }

    // The message revision is Admin's stream revision, read from the event after the relay's JSON round trip.
    [Fact]
    public void ChangedProduct_RoundTripsThroughJson_MapsToProductChangedMessageAtItsRevision()
    {
        // Arrange
        var id = Guid.NewGuid();
        var product = new Product(id, "Latte", "Espresso and steamed milk", 3.5m);
        product.Change("Latte", "Double shot", 4m);
        var changed = product.GetPendingEvents().Last().ShouldBeOfType<ProductChanged>();

        // Act
        var mapping = _sut.Map(RoundTrip(changed));

        // Assert
        mapping.ShouldBeOfType<OutboxMapping.Publish>().Message
               .ShouldBe(new ProductChangedMessage(id, "Latte", "Double shot", 4m, 1));
    }

    [Fact]
    public void DeletedProduct_MapsToProductDeletedMessageAtItsRevision()
    {
        // Arrange
        var id = Guid.NewGuid();
        var product = new Product(id, "Latte", "", 3.5m);
        product.Change("Latte", "Double shot", 4m);
        product.Delete();
        var deleted = product.GetPendingEvents().Last().ShouldBeOfType<ProductDeleted>();

        // Act
        var mapping = _sut.Map(RoundTrip(deleted));

        // Assert
        mapping.ShouldBeOfType<OutboxMapping.Publish>().Message.ShouldBe(new ProductDeletedMessage(id, 2));
    }

    [Fact]
    public void OtherEvents_AreIgnored()
    {
        _sut.Map(new OtherEvent()).ShouldBeOfType<OutboxMapping.Ignore>();
    }

    private sealed record OtherEvent : Event;

    // Serializes and deserializes as EventExtensions.AsEventData and AsAggregateEvent do (default JsonSerializerOptions).
    private static Event RoundTrip(Event @event)
    {
        var data = JsonSerializer.SerializeToUtf8Bytes(@event, @event.GetType());
        return (Event)JsonSerializer.Deserialize(data, @event.GetType());
    }
}
