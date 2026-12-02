using FakeItEasy;
using NCafe.Admin.Domain.ReadModels;
using Shouldly;
using System.Net;
using System.Text.Json;

namespace NCafe.Admin.Api.Tests;

public class GetProductsTests(AdminWebApplicationFactory<Program> factory) : IClassFixture<AdminWebApplicationFactory<Program>>
{
    private readonly AdminWebApplicationFactory<Program> _factory = factory;
    private readonly HttpClient _client = factory.CreateClient();

    [Fact]
    public async Task GetProducts_ReturnsTheVersion()
    {
        var id = Guid.NewGuid();
        A.CallTo(() => _factory.FakeReadModelRepository.GetAll())
            .Returns([new Product { Id = id, Name = "Latte", Price = 4.5m, Version = 3 }]);

        var response = await _client.GetAsync("/products");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var products = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var product = products.RootElement.EnumerateArray().ShouldHaveSingleItem();
        product.GetProperty("id").GetGuid().ShouldBe(id);
        product.GetProperty("version").GetInt64().ShouldBe(3);
    }
}
