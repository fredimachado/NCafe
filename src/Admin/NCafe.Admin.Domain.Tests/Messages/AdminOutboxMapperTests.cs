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
        var product = new Product(id, "Latte", "", 3.5m);
        var created = product.GetPendingEvents().Single().ShouldBeOfType<ProductCreated>();

        // Act
        var mapping = _sut.Map(RoundTrip(created));

        // Assert
        mapping.ShouldBeOfType<OutboxMapping.Publish>().Message.ShouldBe(new ProductCreatedMessage(id, "Latte", 3.5m));
    }

    [Fact]
    public void DeletedProduct_MapsToProductDeletedMessage()
    {
        // Arrange
        var id = Guid.NewGuid();
        var product = new Product(id, "Latte", "", 3.5m);
        product.Delete();
        var deleted = product.GetPendingEvents().Last().ShouldBeOfType<ProductDeleted>();

        // Act
        var mapping = _sut.Map(RoundTrip(deleted));

        // Assert
        mapping.ShouldBeOfType<OutboxMapping.Publish>().Message.ShouldBe(new ProductDeletedMessage(id));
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
