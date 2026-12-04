using FakeItEasy;
using Microsoft.AspNetCore.Mvc;
using NCafe.Cashier.Domain.Entities;
using NCafe.Core.Domain;
using Shouldly;
using System.Net;
using System.Net.Http.Json;

namespace NCafe.Cashier.Api.Tests;

public class RemoveItemFromOrderTests(CashierWebApplicationFactory<Program> factory) : IClassFixture<CashierWebApplicationFactory<Program>>
{
    private readonly CashierWebApplicationFactory<Program> _factory = factory;
    private readonly HttpClient _client = factory.CreateClient();

    [Fact]
    public async Task RemoveItem_WithoutVersion_ReturnsBadRequestProblem()
    {
        var orderId = Guid.NewGuid();

        var response = await _client.PostAsJsonAsync(
            "/orders/remove-item",
            new { OrderId = orderId, ProductId = Guid.NewGuid(), Quantity = 1 });

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (response.Content.Headers.ContentType?.MediaType).ShouldBe("application/problem+json");
        (await response.Content.ReadFromJsonAsync<ProblemDetails>()).ShouldNotBeNull();
        A.CallTo(() => _factory.FakeRepository.GetById<Order>(orderId, A<long>._)).MustNotHaveHappened();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task RemoveItem_WithQuantityBelowOne_ReturnsBadRequestProblem(int quantity)
    {
        var orderId = Guid.NewGuid();
        var productId = Guid.NewGuid();
        var order = new Order(orderId, "cashier-1", DateTimeOffset.UtcNow);
        order.AddItem(new Domain.ValueObjects.OrderItem(productId, "Latte", 2, 4));
        A.CallTo(() => _factory.FakeRepository.GetById<Order>(orderId, 0)).Returns(order);

        var response = await _client.PostAsJsonAsync(
            "/orders/remove-item",
            new { OrderId = orderId, ProductId = productId, Quantity = quantity, Version = 0 });

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (response.Content.Headers.ContentType?.MediaType).ShouldBe("application/problem+json");
        var problem = (await response.Content.ReadFromJsonAsync<ProblemDetails>()).ShouldNotBeNull();
        problem.Detail.ShouldBe($"The quantity '{quantity}' must be greater than zero.");
        A.CallTo(() => _factory.FakeRepository.Save(A<AggregateRoot>.That.Matches(aggregate => aggregate.Id == orderId)))
            .MustNotHaveHappened();
    }

    [Fact]
    public async Task RemoveItem_ReturnsTheNewVersion()
    {
        var orderId = Guid.NewGuid();
        var productId = Guid.NewGuid();
        var order = new Order(orderId, "cashier-1", DateTimeOffset.UtcNow);
        order.AddItem(new Domain.ValueObjects.OrderItem(productId, "Latte", 2, 4));
        A.CallTo(() => _factory.FakeRepository.GetById<Order>(orderId, 2)).Returns(order);
        A.CallTo(() => _factory.FakeRepository.Save(A<AggregateRoot>.That.Matches(aggregate => aggregate.Id == orderId)))
            .Returns(5L);

        var response = await _client.PostAsJsonAsync(
            "/orders/remove-item",
            new { OrderId = orderId, ProductId = productId, Quantity = 1, Version = 2 });

        response.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        (response.Content.Headers.ContentType?.MediaType).ShouldBe("application/json");
        (await response.Content.ReadAsStringAsync()).ShouldBe("""{"version":5}""");
    }
}
