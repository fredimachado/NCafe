using FakeItEasy;
using Microsoft.AspNetCore.Mvc;
using NCafe.Barista.Domain.Entities;
using NCafe.Core.Domain;
using NCafe.Core.Exceptions;
using Shouldly;
using System.Net;
using System.Net.Http.Json;

namespace NCafe.Barista.Api.Tests;

public class StartOrderTests(BaristaWebApplicationFactory<Program> factory) : IClassFixture<BaristaWebApplicationFactory<Program>>
{
    private readonly BaristaWebApplicationFactory<Program> _factory = factory;
    private readonly HttpClient _client = factory.CreateClient();

    [Fact]
    public async Task StartOrder_UnknownOrder_ReturnsNotFoundProblem()
    {
        var id = Guid.NewGuid();
        A.CallTo(() => _factory.FakeRepository.GetById<BaristaOrder>(id, 0))
            .Returns(Task.FromResult<BaristaOrder>(null!));

        var response = await _client.PostAsJsonAsync("/orders/started", new { OrderId = id, Version = 0 });

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (response.Content.Headers.ContentType?.MediaType).ShouldBe("application/problem+json");
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        problem.ShouldNotBeNull();
        problem.Detail.ShouldBe($"Order '{id}' was not found.");
    }

    [Fact]
    public async Task StartOrder_WithoutVersion_ReturnsBadRequestProblem()
    {
        var id = Guid.NewGuid();

        var response = await _client.PostAsJsonAsync("/orders/started", new { OrderId = id });

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (response.Content.Headers.ContentType?.MediaType).ShouldBe("application/problem+json");
        A.CallTo(() => _factory.FakeRepository.GetById<BaristaOrder>(id, A<long>._)).MustNotHaveHappened();
    }

    [Fact]
    public async Task StartOrder_ChangedBySomeoneElse_ReturnsVersionConflictProblem()
    {
        var id = Guid.NewGuid();
        A.CallTo(() => _factory.FakeRepository.GetById<BaristaOrder>(id, 0))
            .ThrowsAsync(new AggregateConflictException(typeof(BaristaOrder), id));

        var response = await _client.PostAsJsonAsync("/orders/started", new { OrderId = id, Version = 0 });

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (response.Content.Headers.ContentType?.MediaType).ShouldBe("application/problem+json");
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        problem.ShouldNotBeNull();
        problem.Type.ShouldBe("/problems/version-conflict");
        problem.Detail.ShouldBe($"BaristaOrder '{id}' was changed by someone else.");
    }

    [Fact]
    public async Task StartOrder_CompletedOrder_ReturnsConflictProblemWithTheReason()
    {
        var id = Guid.NewGuid();
        var order = new BaristaOrder(id, [new(Guid.NewGuid(), "Latte", 1, 4)], "John Doe");
        order.CompletePreparation();
        A.CallTo(() => _factory.FakeRepository.GetById<BaristaOrder>(id, 1)).Returns(order);

        var response = await _client.PostAsJsonAsync("/orders/started", new { OrderId = id, Version = 1 });

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (response.Content.Headers.ContentType?.MediaType).ShouldBe("application/problem+json");
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        problem.ShouldNotBeNull();
        problem.Detail.ShouldBe($"Cannot start preparing order '{id}' when it is completed.");
        A.CallTo(() => _factory.FakeRepository.Save(A<AggregateRoot>.That.Matches(o => o.Id == id))).MustNotHaveHappened();
    }

    [Fact]
    public async Task StartOrder_CanceledOrder_ReturnsConflictProblem()
    {
        var id = Guid.NewGuid();
        var order = new BaristaOrder(id, [new(Guid.NewGuid(), "Latte", 1, 4)], "John Doe");
        order.Cancel(DateTimeOffset.UnixEpoch);
        A.CallTo(() => _factory.FakeRepository.GetById<BaristaOrder>(id, 1)).Returns(order);

        var response = await _client.PostAsJsonAsync("/orders/started", new { OrderId = id, Version = 1 });

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (response.Content.Headers.ContentType?.MediaType).ShouldBe("application/problem+json");
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        problem.ShouldNotBeNull();
        problem.Type.ShouldBe("https://tools.ietf.org/html/rfc9110#section-15.5.10");
        problem.Detail.ShouldBe($"Order '{id}' was canceled.");
        A.CallTo(() => _factory.FakeRepository.Save(A<AggregateRoot>.That.Matches(o => o.Id == id))).MustNotHaveHappened();
    }

    [Fact]
    public async Task StartOrder_ReturnsAcceptedWithTheNewVersion()
    {
        var id = Guid.NewGuid();
        A.CallTo(() => _factory.FakeRepository.GetById<BaristaOrder>(id, 4))
            .Returns(new BaristaOrder(id, [new(Guid.NewGuid(), "Latte", 1, 4)], "John Doe"));
        A.CallTo(() => _factory.FakeRepository.Save(A<AggregateRoot>.That.Matches(o => o.Id == id))).Returns(5L);

        var response = await _client.PostAsJsonAsync("/orders/started", new { OrderId = id, Version = 4 });

        response.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        (await response.Content.ReadAsStringAsync()).ShouldBe("""{"version":5}""");
    }
}
