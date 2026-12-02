using FakeItEasy;
using Microsoft.AspNetCore.Mvc;
using NCafe.Barista.Domain.Entities;
using Shouldly;
using System.Net;
using System.Net.Http.Json;

namespace NCafe.Barista.Api.Tests;

public class CompleteOrderTests(BaristaWebApplicationFactory<Program> factory) : IClassFixture<BaristaWebApplicationFactory<Program>>
{
    private readonly BaristaWebApplicationFactory<Program> _factory = factory;
    private readonly HttpClient _client = factory.CreateClient();

    [Fact]
    public async Task CompleteOrder_UnknownOrder_ReturnsNotFoundProblem()
    {
        var id = Guid.NewGuid();
        A.CallTo(() => _factory.FakeRepository.GetById<BaristaOrder>(id))
            .Returns(Task.FromResult<BaristaOrder>(null!));

        var response = await _client.PostAsJsonAsync("/orders/prepared", new { OrderId = id });

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (response.Content.Headers.ContentType?.MediaType).ShouldBe("application/problem+json");
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        problem.ShouldNotBeNull();
        problem.Detail.ShouldBe($"Order '{id}' was not found.");
    }
}
