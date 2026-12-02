using Microsoft.AspNetCore.Mvc;
using Shouldly;
using System.Net;
using System.Net.Http.Json;

namespace NCafe.Cashier.Api.Tests;

public class CreateOrderTests(CashierWebApplicationFactory<Program> factory) : IClassFixture<CashierWebApplicationFactory<Program>>
{
    private readonly CashierWebApplicationFactory<Program> _factory = factory;
    private readonly HttpClient _client = factory.CreateClient();

    [Fact]
    public async Task CreateOrder_ShouldReturnOrderId()
    {
        // Act
        var response = await _client.PostAsJsonAsync("/orders", new { CreatedBy = "cashier-1" });

        // Assert
        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        var content = await response.Content.ReadFromJsonAsync<Guid>();
        content.ShouldNotBe(Guid.Empty);
    }

    [Fact]
    public async Task CreateOrder_WithoutCreatedBy_ReturnsBadRequestProblem()
    {
        var response = await _client.PostAsJsonAsync("/orders", new { CreatedBy = "" });

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        var problem = await ReadProblem(response);
        problem.Detail.ShouldBe("The order creator must not be null or empty.");
    }

    private static async Task<ProblemDetails> ReadProblem(HttpResponseMessage response)
    {
        (response.Content.Headers.ContentType?.MediaType).ShouldBe("application/problem+json");
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        problem.ShouldNotBeNull();
        return problem;
    }
}
