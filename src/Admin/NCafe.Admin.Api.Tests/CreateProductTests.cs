using FakeItEasy;
using Microsoft.AspNetCore.Mvc;
using NCafe.Admin.Domain.Entities;
using Shouldly;
using System.Net;
using System.Net.Http.Json;

namespace NCafe.Admin.Api.Tests;

public class CreateProductTests(AdminWebApplicationFactory<Program> factory) : IClassFixture<AdminWebApplicationFactory<Program>>
{
    private readonly AdminWebApplicationFactory<Program> _factory = factory;
    private readonly HttpClient _client = factory.CreateClient();

    [Fact]
    public async Task CreateProduct_WithoutDescription_SavesAnEmptyDescription()
    {
        var name = $"Latte {Guid.NewGuid():N}";

        var response = await _client.PostAsJsonAsync("/products", new { Name = name, Price = 4.5m });

        response.StatusCode.ShouldBe(HttpStatusCode.Created);
        A.CallTo(() => _factory.FakeRepository.Save(A<Product>.That.Matches(p => p.Name == name && p.Description == "")))
            .MustHaveHappenedOnceExactly();
    }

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

    [Fact]
    public async Task CreateProduct_TooLongName_ReturnsBadRequestProblem()
    {
        var name = new string('x', 101);

        var response = await _client.PostAsJsonAsync("/products", new { Name = name, Price = 4.5m });

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (response.Content.Headers.ContentType?.MediaType).ShouldBe("application/problem+json");
        var problem = (await response.Content.ReadFromJsonAsync<ProblemDetails>()).ShouldNotBeNull();
        problem.Detail.ShouldBe("The product name must be at most 100 characters.");
        A.CallTo(() => _factory.FakeRepository.Save(A<Product>.That.Matches(p => p.Name == name))).MustNotHaveHappened();
    }
}
