using FakeItEasy;
using Microsoft.AspNetCore.Mvc;
using NCafe.Cashier.Domain.Entities;
using Product = NCafe.Cashier.Domain.ReadModels.Product;
using NCafe.Core.Domain;
using Shouldly;
using System.Net;
using System.Net.Http.Json;

namespace NCafe.Cashier.Api.Tests;

public class AddItemToOrderTests(CashierWebApplicationFactory<Program> factory) : IClassFixture<CashierWebApplicationFactory<Program>>
{
    private readonly CashierWebApplicationFactory<Program> _factory = factory;
    private readonly HttpClient _client = factory.CreateClient();

    [Fact]
    public async Task AddItemToOrder_ReturnsTheNewVersion()
    {
        // Arrange
        var orderId = Guid.NewGuid();
        var productId = Guid.NewGuid();

        A.CallTo(() => _factory.FakeRepository.GetById<Order>(orderId, 0))
            .Returns(Task.FromResult(new Order(orderId, "cashier-1", DateTimeOffset.UtcNow)));
        A.CallTo(() => _factory.FakeRepository.Save(A<AggregateRoot>.That.Matches(order => order.Id == orderId)))
            .Returns(1L);

        A.CallTo(() => _factory.FakeProductRepository.GetById(productId))
            .Returns(new Product { Name = "Latte", Price = 5 });

        // Act
        var response = await _client.PostAsJsonAsync(
            $"/orders/add-item",
            new { OrderId = orderId, ProductId = productId, Quantity = 1, Version = 0 });

        // Assert
        response.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        (await response.Content.ReadAsStringAsync()).ShouldBe("""{"version":1,"name":"Latte","unitPrice":5}""");
    }

    [Fact]
    public async Task AddItemToOrder_WithoutVersion_ReturnsBadRequestProblem()
    {
        var orderId = Guid.NewGuid();

        var response = await _client.PostAsJsonAsync(
            "/orders/add-item",
            new { OrderId = orderId, ProductId = Guid.NewGuid(), Quantity = 1 });

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        await ReadProblem(response);
        A.CallTo(() => _factory.FakeRepository.GetById<Order>(orderId, A<long>._)).MustNotHaveHappened();
    }

    [Fact]
    public async Task AddItemToOrder_ZeroQuantity_ReturnsBadRequestProblem()
    {
        var orderId = Guid.NewGuid();
        var productId = Guid.NewGuid();
        A.CallTo(() => _factory.FakeRepository.GetById<Order>(orderId, 0))
            .Returns(new Order(orderId, "cashier-1", DateTimeOffset.UtcNow));
        A.CallTo(() => _factory.FakeProductRepository.GetById(productId))
            .Returns(new Product { Name = "Latte", Price = 5 });

        var response = await _client.PostAsJsonAsync(
            "/orders/add-item",
            new { OrderId = orderId, ProductId = productId, Quantity = 0, Version = 0 });

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        var problem = await ReadProblem(response);
        problem.Detail.ShouldBe("The quantity '0' must be greater than zero.");
    }

    [Fact]
    public async Task AddItemToOrder_DeletedProduct_ReturnsNotFoundProblem()
    {
        var orderId = Guid.NewGuid();
        var productId = Guid.NewGuid();
        A.CallTo(() => _factory.FakeRepository.GetById<Order>(orderId, 0))
            .Returns(new Order(orderId, "cashier-1", DateTimeOffset.UtcNow));
        A.CallTo(() => _factory.FakeProductRepository.GetById(productId))
            .Returns(new Product { Id = productId, IsDeleted = true });

        var response = await _client.PostAsJsonAsync(
            "/orders/add-item",
            new { OrderId = orderId, ProductId = productId, Quantity = 1, Version = 0 });

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        var problem = await ReadProblem(response);
        problem.Detail.ShouldBe($"Product '{productId}' was not found.");
    }

    private static async Task<ProblemDetails> ReadProblem(HttpResponseMessage response)
    {
        (response.Content.Headers.ContentType?.MediaType).ShouldBe("application/problem+json");
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        problem.ShouldNotBeNull();
        return problem;
    }
}
