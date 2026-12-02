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
}
