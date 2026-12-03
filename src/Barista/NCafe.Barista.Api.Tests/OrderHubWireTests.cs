using System.Text.Json;
using FakeItEasy;
using Microsoft.Extensions.DependencyInjection;
using NCafe.Barista.Api.Messaging;
using NCafe.Barista.Domain.Entities;
using NCafe.Barista.Domain.Messages;
using Shouldly;

namespace NCafe.Barista.Api.Tests;

public class OrderHubWireTests(BaristaWebApplicationFactory<Program> factory)
    : IClassFixture<BaristaWebApplicationFactory<Program>>
{
    [Fact]
    public async Task PlacedOrder_ReachesAScreenAsReceiveOrder()
    {
        var id = Guid.NewGuid();
        A.CallTo(() => factory.FakeRepository.Save(A<BaristaOrder>.That.Matches(order => order.Id == id)))
            .Returns(0L);
        await using var screen = await ScreenConnection.Open(factory, "ReceiveOrder");
        using var scope = factory.Services.CreateScope();
        var subscriber = scope.ServiceProvider.GetRequiredService<CashierMessagesSubscriber>();

        await subscriber.Handle(new OrderPlacedMessage(id, [new OrderItem(Guid.NewGuid(), "Latte", 2, 3.5m)], "Ada"));

        var payload = await screen.Next("ReceiveOrder", id);
        payload.EnumerateObject().Select(property => property.Name).Order(StringComparer.Ordinal)
            .ShouldBe(["customer", "id", "orderItems", "orderPlacedAt", "preparationStartedAt", "remake", "version"]);
        payload.GetProperty("id").GetGuid().ShouldBe(id);
        payload.GetProperty("customer").GetString().ShouldBe("Ada");
        payload.GetProperty("orderPlacedAt").TryGetDateTimeOffset(out _).ShouldBeTrue();
        payload.GetProperty("preparationStartedAt").ValueKind.ShouldBe(JsonValueKind.Null);
        payload.GetProperty("version").GetInt64().ShouldBe(0);
        payload.GetProperty("remake").GetInt32().ShouldBe(0);
        var item = payload.GetProperty("orderItems").EnumerateArray().ShouldHaveSingleItem();
        item.EnumerateObject().Select(property => property.Name).Order(StringComparer.Ordinal)
            .ShouldBe(["name", "quantity"]);
        item.GetProperty("name").GetString().ShouldBe("Latte");
        item.GetProperty("quantity").GetInt32().ShouldBe(2);
    }

    [Fact]
    public async Task CanceledOrder_ReachesAScreenAsOrderCanceled()
    {
        var id = Guid.NewGuid();
        var order = new BaristaOrder(id, [new Domain.ValueObjects.OrderItem(Guid.NewGuid(), "Latte", 2, 3.5m)], "Ada");
        A.CallTo(() => factory.FakeRepository.GetLatest<BaristaOrder>(id)).Returns(order);
        await using var screen = await ScreenConnection.Open(factory, "OrderCanceled");
        using var scope = factory.Services.CreateScope();
        var subscriber = scope.ServiceProvider.GetRequiredService<CashierMessagesSubscriber>();

        await subscriber.Handle(new OrderCanceledMessage(id, DateTimeOffset.UtcNow));

        var payload = await screen.Next("OrderCanceled", id);
        var property = payload.EnumerateObject().ShouldHaveSingleItem();
        property.Name.ShouldBe("id");
        property.Value.GetGuid().ShouldBe(id);
    }
}
