using FakeItEasy;
using Microsoft.AspNetCore.Mvc;
using NCafe.Admin.Domain.Entities;
using NCafe.Core.Domain;
using NCafe.Core.Exceptions;
using Shouldly;
using System.Net;
using System.Net.Http.Json;

namespace NCafe.Admin.Api.Tests;

public class ChangeProductTests(AdminWebApplicationFactory<Program> factory) : IClassFixture<AdminWebApplicationFactory<Program>>
{
    private readonly AdminWebApplicationFactory<Program> _factory = factory;
    private readonly HttpClient _client = factory.CreateClient();

    [Fact]
    public async Task ChangeProduct_PassesRouteIdAndBodyVersion_ReturnsTheNewVersion()
    {
        var id = Guid.NewGuid();
        A.CallTo(() => _factory.FakeRepository.GetById<Product>(id, 3)).Returns(new Product(id, "Latte", "", 4.5m));
        A.CallTo(() => _factory.FakeRepository.Save(A<AggregateRoot>.That.Matches(product => product.Id == id))).Returns(4L);

        var response = await _client.PutAsJsonAsync(
            $"/products/{id}", new { Name = "Flat white", Description = "Velvet milk", Price = 4.2m, Version = 3 });

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync()).ShouldBe("""{"version":4}""");
        A.CallTo(() => _factory.FakeRepository.Save(A<Product>.That.Matches(
                p => p.Id == id && p.Name == "Flat white" && p.Description == "Velvet milk" && p.Price == 4.2m)))
            .MustHaveHappenedOnceExactly();
    }

    [Fact]
    public async Task ChangeProduct_WithoutVersion_ReturnsBadRequestProblem()
    {
        var id = Guid.NewGuid();

        var response = await _client.PutAsJsonAsync($"/products/{id}", new { Name = "Latte", Description = "", Price = 4.5m });

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (response.Content.Headers.ContentType?.MediaType).ShouldBe("application/problem+json");
        A.CallTo(() => _factory.FakeRepository.GetById<Product>(id, A<long>._)).MustNotHaveHappened();
    }

    [Fact]
    public async Task ChangeProduct_ChangedBySomeoneElse_ReturnsVersionConflictProblem()
    {
        var id = Guid.NewGuid();
        A.CallTo(() => _factory.FakeRepository.GetById<Product>(id, 1))
            .ThrowsAsync(new AggregateConflictException(typeof(Product), id));

        var response = await Change(id, version: 1);

        await ShouldBeVersionConflict(response, id);
    }

    [Fact]
    public async Task ChangeProduct_UnknownProduct_ReturnsNotFoundProblem()
    {
        var id = Guid.NewGuid();
        A.CallTo(() => _factory.FakeRepository.GetById<Product>(id, 0)).Returns(Task.FromResult<Product>(null!));

        var response = await Change(id, version: 0);

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        var problem = await ReadProblem(response);
        problem.Detail.ShouldBe($"Product with id '{id}' was not found.");
    }

    // EventStoreRepository.GetById compares the revision before any domain rule runs: a stream already at revision 1
    // (created, then deleted) loaded at version 0 throws AggregateConflictException (IRepository's contract, pinned on
    // real KurrentDB by EventStoreRepositoryTests.GetById_AtOtherVersion_ThrowsAggregateConflict).
    [Fact]
    public async Task ChangeProduct_AfterADeleteTheScreenDidNotSee_ReturnsVersionConflictProblem()
    {
        var id = Guid.NewGuid();
        A.CallTo(() => _factory.FakeRepository.GetById<Product>(id, 0))
            .ThrowsAsync(new AggregateConflictException(typeof(Product), id));

        var response = await Change(id, version: 0);

        await ShouldBeVersionConflict(response, id);
    }

    [Fact]
    public async Task ChangeProduct_TooLongDescription_ReturnsBadRequestProblem()
    {
        var id = Guid.NewGuid();
        A.CallTo(() => _factory.FakeRepository.GetById<Product>(id, 0)).Returns(new Product(id, "Latte", "", 4.5m));

        var response = await _client.PutAsJsonAsync(
            $"/products/{id}", new { Name = "Latte", Description = new string('x', 201), Price = 4.5m, Version = 0 });

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        var problem = await ReadProblem(response);
        problem.Detail.ShouldBe("The product description must be at most 200 characters.");
        A.CallTo(() => _factory.FakeRepository.Save(A<AggregateRoot>.That.Matches(product => product.Id == id)))
            .MustNotHaveHappened();
    }

    private Task<HttpResponseMessage> Change(Guid id, long version) =>
        _client.PutAsJsonAsync($"/products/{id}", new { Name = "Latte", Description = "", Price = 4.5m, Version = version });

    private static async Task ShouldBeVersionConflict(HttpResponseMessage response, Guid id)
    {
        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        var problem = await ReadProblem(response);
        problem.Type.ShouldBe("/problems/version-conflict");
        problem.Detail.ShouldBe($"Product '{id}' was changed by someone else.");
    }

    private static async Task<ProblemDetails> ReadProblem(HttpResponseMessage response)
    {
        (response.Content.Headers.ContentType?.MediaType).ShouldBe("application/problem+json");
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        problem.ShouldNotBeNull();
        return problem;
    }
}
