using FakeItEasy;
using Microsoft.AspNetCore.Mvc;
using NCafe.Cashier.Domain.Entities;
using NCafe.Core.Domain;
using NCafe.Core.Exceptions;
using Shouldly;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

namespace NCafe.Cashier.Api.Tests;

public class PlaceOrderTests(CashierWebApplicationFactory<Program> factory) : IClassFixture<CashierWebApplicationFactory<Program>>
{
    private readonly CashierWebApplicationFactory<Program> _factory = factory;
    private readonly HttpClient _client = factory.CreateClient();

    [Fact]
    public async Task PlaceOrder_WithBrokerUnavailable_SavesOrderAndReturnsAccepted()
    {
        // Arrange
        var orderId = Guid.NewGuid();
        var order = new Order(orderId, "cashier-1", DateTimeOffset.UtcNow);
        order.AddItem(new Domain.ValueObjects.OrderItem(Guid.NewGuid(), "Latte", 1, 4));
        A.CallTo(() => _factory.FakeRepository.GetById<Order>(orderId, 0))
            .Returns(Task.FromResult(order));
        A.CallTo(() => _factory.FakeRepository.Save(order)).Returns(1L);
        // The factory's IConnection is a strict fake: any broker call fails the request.

        // Act
        var response = await _client.PostAsJsonAsync("/orders/place", new { OrderId = orderId, Customer = new { Name = "John Doe" }, Version = 0 });

        // Assert
        response.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        A.CallTo(() => _factory.FakeRepository.Save(A<Order>.That.Matches(o => o.Id == orderId && o.Status == OrderStatus.Placed)))
            .MustHaveHappenedOnceExactly();
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        body.RootElement.GetProperty("version").GetInt64().ShouldBe(1);
        body.RootElement.GetProperty("total").GetDecimal().ShouldBe(4m);
    }

    [Fact]
    public async Task PlaceOrder_UnknownOrder_ReturnsNotFoundProblem()
    {
        var orderId = Guid.NewGuid();
        A.CallTo(() => _factory.FakeRepository.GetById<Order>(orderId, 0))
            .Returns(Task.FromResult<Order>(null!));

        var response = await _client.PostAsJsonAsync("/orders/place", new { OrderId = orderId, Customer = new { Name = "Ana" }, Version = 0 });

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        var problem = await ReadProblem(response);
        problem.Title.ShouldBe("Not Found");
        problem.Detail.ShouldBe($"Order '{orderId}' was not found.");
    }

    [Fact]
    public async Task PlaceOrder_EmptyOrder_ReturnsConflictProblem()
    {
        var orderId = Guid.NewGuid();
        var order = new Order(orderId, "cashier-1", DateTimeOffset.UtcNow);
        A.CallTo(() => _factory.FakeRepository.GetById<Order>(orderId, 0)).Returns(order);

        var response = await _client.PostAsJsonAsync("/orders/place", new { OrderId = orderId, Customer = new { Name = "Ana" }, Version = 0 });

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        var problem = await ReadProblem(response);
        problem.Detail.ShouldBe($"Cannot place order '{orderId}' when item list is empty.");
        problem.Type.ShouldBe("https://tools.ietf.org/html/rfc9110#section-15.5.10");
    }

    [Fact]
    public async Task PlaceOrder_ChangedBySomeoneElse_ReturnsVersionConflictProblem()
    {
        var orderId = Guid.NewGuid();
        A.CallTo(() => _factory.FakeRepository.GetById<Order>(orderId, 0))
            .ThrowsAsync(new AggregateConflictException(typeof(Order), orderId));

        var response = await _client.PostAsJsonAsync("/orders/place", new { OrderId = orderId, Customer = new { Name = "Ana" }, Version = 0 });

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        var problem = await ReadProblem(response);
        problem.Type.ShouldBe("/problems/version-conflict");
        problem.Detail.ShouldBe($"Order '{orderId}' was changed by someone else.");
    }

    [Fact]
    public async Task PlaceOrder_WithoutVersion_ReturnsBadRequestProblem()
    {
        var orderId = Guid.NewGuid();

        var response = await _client.PostAsJsonAsync("/orders/place", new { OrderId = orderId, Customer = new { Name = "Ana" } });

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        await ReadProblem(response);
        A.CallTo(() => _factory.FakeRepository.GetById<Order>(orderId, A<long>._)).MustNotHaveHappened();
    }

    [Fact]
    public async Task PlaceOrder_CustomerNameTooShort_ReturnsBadRequestProblem()
    {
        var response = await _client.PostAsJsonAsync("/orders/place", new { OrderId = Guid.NewGuid(), Customer = new { Name = "J" }, Version = 0 });

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        var problem = await ReadProblem(response);
        problem.Detail.ShouldBe("The customer name must have at least 2 characters.");
    }

    [Fact]
    public async Task PlaceOrder_WhitespaceCustomerName_ReturnsBadRequestProblem()
    {
        var orderId = Guid.NewGuid();

        var response = await _client.PostAsJsonAsync("/orders/place", new { OrderId = orderId, Customer = new { Name = "   " }, Version = 0 });

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        var problem = await ReadProblem(response);
        problem.Detail.ShouldBe("The customer name must have at least 2 characters.");
        A.CallTo(() => _factory.FakeRepository.GetById<Order>(orderId, A<long>._)).MustNotHaveHappened();
    }

    [Fact]
    public async Task PlaceOrder_StoresTheCustomerNameWithoutSurroundingSpaces()
    {
        var orderId = Guid.NewGuid();
        var order = new Order(orderId, "cashier-1", DateTimeOffset.UtcNow);
        order.AddItem(new Domain.ValueObjects.OrderItem(Guid.NewGuid(), "Latte", 1, 4));
        A.CallTo(() => _factory.FakeRepository.GetById<Order>(orderId, 0)).Returns(order);

        var response = await _client.PostAsJsonAsync("/orders/place", new { OrderId = orderId, Customer = new { Name = "  Ana " }, Version = 0 });

        response.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        order.Customer.Name.ShouldBe("Ana");
    }

    [Fact]
    public async Task PlaceOrder_WithoutCustomer_ReturnsBadRequestProblem()
    {
        var orderId = Guid.NewGuid();
        var order = new Order(orderId, "cashier-1", DateTimeOffset.UtcNow);
        order.AddItem(new Domain.ValueObjects.OrderItem(Guid.NewGuid(), "Latte", 1, 4));
        A.CallTo(() => _factory.FakeRepository.GetById<Order>(orderId, 0)).Returns(order);

        var response = await _client.PostAsJsonAsync("/orders/place", new { OrderId = orderId, Version = 0 });

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        var problem = await ReadProblem(response);
        problem.Detail.ShouldBe("The customer name must have at least 2 characters.");
    }

    [Fact]
    public async Task PlaceOrder_MalformedJson_ReturnsBadRequestProblem()
    {
        using var body = new StringContent("{", Encoding.UTF8, "application/json");

        var response = await _client.PostAsync("/orders/place", body);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        var problem = await ReadProblem(response);
        problem.Detail.ShouldNotBeNullOrEmpty();
    }

    [Fact]
    public async Task PlaceOrder_UnexpectedFailure_ReturnsServerErrorWithoutDetail()
    {
        var orderId = Guid.NewGuid();
        A.CallTo(() => _factory.FakeRepository.GetById<Order>(orderId, 0))
            .ThrowsAsync(new InvalidOperationException("sensitive internals"));

        var response = await _client.PostAsJsonAsync("/orders/place", new { OrderId = orderId, Customer = new { Name = "Ana" }, Version = 0 });

        response.StatusCode.ShouldBe(HttpStatusCode.InternalServerError);
        var problem = await ReadProblem(response);
        problem.Title.ShouldBe("Internal Server Error");
        problem.Detail.ShouldBeNull();
        (await response.Content.ReadAsStringAsync()).ShouldNotContain("sensitive");
    }

    [Fact]
    public async Task PlaceOrder_RepositoryArgumentFailure_ReturnsServerErrorWithoutDetail()
    {
        var orderId = Guid.NewGuid();
        A.CallTo(() => _factory.FakeRepository.GetById<Order>(orderId, 0))
            .ThrowsAsync(new ArgumentNullException("type", "sensitive internals"));

        var response = await _client.PostAsJsonAsync("/orders/place", new { OrderId = orderId, Customer = new { Name = "Ana" }, Version = 0 });

        response.StatusCode.ShouldBe(HttpStatusCode.InternalServerError);
        var problem = await ReadProblem(response);
        problem.Title.ShouldBe("Internal Server Error");
        problem.Detail.ShouldBeNull();
        (await response.Content.ReadAsStringAsync()).ShouldNotContain("sensitive");
    }

    private static async Task<ProblemDetails> ReadProblem(HttpResponseMessage response)
    {
        (response.Content.Headers.ContentType?.MediaType).ShouldBe("application/problem+json");
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        problem.ShouldNotBeNull();
        problem.Status.ShouldBe((int)response.StatusCode);
        problem.Type.ShouldNotBeNullOrEmpty();
        problem.Extensions.ContainsKey("traceId").ShouldBeTrue();
        return problem;
    }
}
