using Microsoft.AspNetCore.Mvc;
using Shouldly;
using System.Net;
using System.Net.Http.Json;

namespace NCafe.Admin.Api.Tests;

public class CreateProductTests(AdminWebApplicationFactory<Program> factory) : IClassFixture<AdminWebApplicationFactory<Program>>
{
    private readonly HttpClient _client = factory.CreateClient();

    [Fact]
    public async Task CreateProduct_EmptyName_ReturnsBadRequestProblem()
    {
        var response = await _client.PostAsJsonAsync("/products", new { Name = "", Price = 4.5m });

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (response.Content.Headers.ContentType?.MediaType).ShouldBe("application/problem+json");
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        problem.ShouldNotBeNull();
        problem.Detail.ShouldBe("The product name must not be null or empty.");
    }
}
