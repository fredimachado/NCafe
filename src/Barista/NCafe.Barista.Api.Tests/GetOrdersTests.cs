using FakeItEasy;
using NCafe.Barista.Domain.ReadModels;
using Shouldly;
using System.Net;
using System.Text.Json;

namespace NCafe.Barista.Api.Tests;

public class GetOrdersTests(BaristaWebApplicationFactory<Program> factory) : IClassFixture<BaristaWebApplicationFactory<Program>>
{
    private readonly BaristaWebApplicationFactory<Program> _factory = factory;
    private readonly HttpClient _client = factory.CreateClient();

    [Fact]
    public async Task GetOrders_ReturnsTheVersion()
    {
        var id = Guid.NewGuid();
        A.CallTo(() => _factory.FakeReadModelRepository.GetAll()).Returns(
        [
            new BaristaOrder { Id = id, CustomerName = "Ana", Items = [], OrderPlacedAt = DateTimeOffset.UtcNow, Version = 1 },
        ]);

        var response = await _client.GetAsync("/orders");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var orders = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var order = orders.RootElement.EnumerateArray().ShouldHaveSingleItem();
        order.GetProperty("id").GetGuid().ShouldBe(id);
        order.GetProperty("version").GetInt64().ShouldBe(1);
    }

    [Fact]
    public async Task GetOrders_ReturnsPreparationStartedAt()
    {
        var waiting = Guid.NewGuid();
        var started = Guid.NewGuid();
        var startedAt = DateTimeOffset.Parse("2026-12-03T10:00:00.1234567+00:00");
        A.CallTo(() => _factory.FakeReadModelRepository.GetAll()).Returns(
        [
            new BaristaOrder { Id = waiting, CustomerName = "Ana", Items = [], OrderPlacedAt = DateTimeOffset.UtcNow, Version = 0 },
            new BaristaOrder
            {
                Id = started, CustomerName = "Ben", Items = [], OrderPlacedAt = DateTimeOffset.UtcNow, Version = 1,
                PreparationStartedAt = startedAt,
            },
        ]);

        var response = await _client.GetAsync("/orders");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var orders = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var byId = orders.RootElement.EnumerateArray().ToDictionary(order => order.GetProperty("id").GetGuid());
        // The SPA's schema requires the key: null for an order not started, an ISO time with offset otherwise.
        byId[waiting].GetProperty("preparationStartedAt").ValueKind.ShouldBe(JsonValueKind.Null);
        byId[started].GetProperty("preparationStartedAt").GetString().ShouldBe("2026-12-03T10:00:00.1234567+00:00");
    }

    [Fact]
    public async Task GetOrders_ReturnsTheRemake()
    {
        A.CallTo(() => _factory.FakeReadModelRepository.GetAll()).Returns(
        [
            new BaristaOrder { Id = Guid.NewGuid(), CustomerName = "Ana", Items = [], OrderPlacedAt = DateTimeOffset.UtcNow, Version = 5, Remake = 2 },
        ]);

        var response = await _client.GetAsync("/orders");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var orders = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        orders.RootElement.EnumerateArray().ShouldHaveSingleItem().GetProperty("remake").GetInt32().ShouldBe(2);
    }
}
