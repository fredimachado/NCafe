using FakeItEasy;
using Microsoft.AspNetCore.Mvc;
using NCafe.Cashier.Domain.Entities;
using NCafe.Core.Domain;
using Shouldly;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace NCafe.Cashier.Api.Tests;

public class CreateOrderTests(CashierWebApplicationFactory<Program> factory) : IClassFixture<CashierWebApplicationFactory<Program>>
{
    private readonly CashierWebApplicationFactory<Program> _factory = factory;
    private readonly HttpClient _client = factory.CreateClient();

    [Fact]
    public async Task CreateOrder_ReturnsIdAndVersion()
    {
        A.CallTo(() => _factory.FakeRepository.Save(A<AggregateRoot>.That.IsInstanceOf(typeof(Order)))).Returns(0L);

        // Act
        var response = await _client.PostAsJsonAsync("/orders", new { CreatedBy = "cashier-1" });

        // Assert
        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        using var created = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        created.RootElement.GetProperty("id").GetGuid().ShouldNotBe(Guid.Empty);
        created.RootElement.GetProperty("version").GetInt64().ShouldBe(0);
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
