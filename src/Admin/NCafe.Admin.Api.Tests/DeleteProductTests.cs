using FakeItEasy;
using Microsoft.AspNetCore.Mvc;
using NCafe.Admin.Domain.Entities;
using NCafe.Core.Exceptions;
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
        A.CallTo(() => _factory.FakeRepository.GetById<Product>(id, 0))
            .Returns(Task.FromResult<Product>(null!));

        var response = await _client.DeleteAsync($"/products/{id}?version=0");

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (response.Content.Headers.ContentType?.MediaType).ShouldBe("application/problem+json");
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        problem.ShouldNotBeNull();
        problem.Detail.ShouldBe($"Product with id '{id}' was not found.");
    }

    [Fact]
    public async Task DeleteProduct_PassesTheQueryVersion()
    {
        var id = Guid.NewGuid();
        A.CallTo(() => _factory.FakeRepository.GetById<Product>(id, 3)).Returns(new Product(id, "Latte", "", 4.5m));

        var response = await _client.DeleteAsync($"/products/{id}?version=3");

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        A.CallTo(() => _factory.FakeRepository.GetById<Product>(id, 3)).MustHaveHappenedOnceExactly();
    }

    [Fact]
    public async Task DeleteProduct_WithoutVersion_ReturnsBadRequestProblem()
    {
        var id = Guid.NewGuid();

        var response = await _client.DeleteAsync($"/products/{id}");

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (response.Content.Headers.ContentType?.MediaType).ShouldBe("application/problem+json");
        A.CallTo(() => _factory.FakeRepository.GetById<Product>(id, A<long>._)).MustNotHaveHappened();
    }

    [Fact]
    public async Task DeleteProduct_ChangedBySomeoneElse_ReturnsVersionConflictProblem()
    {
        var id = Guid.NewGuid();
        A.CallTo(() => _factory.FakeRepository.GetById<Product>(id, 0))
            .ThrowsAsync(new AggregateConflictException(typeof(Product), id));

        var response = await _client.DeleteAsync($"/products/{id}?version=0");

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (response.Content.Headers.ContentType?.MediaType).ShouldBe("application/problem+json");
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        problem.ShouldNotBeNull();
        problem.Type.ShouldBe("/problems/version-conflict");
        problem.Detail.ShouldBe($"Product '{id}' was changed by someone else.");
    }
}
