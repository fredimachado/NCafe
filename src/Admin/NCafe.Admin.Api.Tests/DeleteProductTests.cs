using FakeItEasy;
using Microsoft.AspNetCore.Mvc;
using NCafe.Admin.Domain.Entities;
using Shouldly;
using System.Net;
using System.Net.Http.Json;

namespace NCafe.Admin.Api.Tests;

public class DeleteProductTests(AdminWebApplicationFactory<Program> factory) : IClassFixture<AdminWebApplicationFactory<Program>>
{
    private readonly AdminWebApplicationFactory<Program> _factory = factory;
    private readonly HttpClient _client = factory.CreateClient();

    [Fact]
    public async Task DeleteProduct_UnknownProduct_ReturnsNotFoundProblem()
    {
        var id = Guid.NewGuid();
        A.CallTo(() => _factory.FakeRepository.GetById<Product>(id))
            .Returns(Task.FromResult<Product>(null!));

        var response = await _client.DeleteAsync($"/products/{id}");

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (response.Content.Headers.ContentType?.MediaType).ShouldBe("application/problem+json");
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        problem.ShouldNotBeNull();
        problem.Detail.ShouldBe($"Product with id '{id}' was not found.");
    }
}
