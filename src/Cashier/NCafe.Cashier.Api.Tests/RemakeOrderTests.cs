using FakeItEasy;
using Microsoft.AspNetCore.Mvc;
using NCafe.Cashier.Domain.Entities;
using NCafe.Cashier.Domain.Events;
using NCafe.Cashier.Domain.Payments;
using NCafe.Cashier.Domain.ValueObjects;
using NCafe.Core.Exceptions;
using Shouldly;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace NCafe.Cashier.Api.Tests;

public class RemakeOrderTests(CashierWebApplicationFactory<Program> factory) : IClassFixture<CashierWebApplicationFactory<Program>>
{
    private const string Route = "/orders/remake";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Remake_CompletedOrHandedOverOrder_ReturnsAcceptedWithTheVersionAndRemake(bool handedOver)
    {
        var order = ReadyOrder();
        if (handedOver)
        {
            order.HandOver(DateTimeOffset.UtcNow);
        }

        A.CallTo(() => factory.FakeRepository.GetById<Order>(order.Id, 4)).Returns(order);
        A.CallTo(() => factory.FakeRepository.Save(order)).Returns(5L);
        // The factory's strict broker fake fails the request if it tries to publish: the outbox relay sends the request.
        using var client = factory.CreateClient();

        using var response = await client.PostAsJsonAsync(Route, new { OrderId = order.Id, Version = 4 });

        response.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        body.RootElement.EnumerateObject().Select(p => p.Name).ShouldBe(["version", "remake"], ignoreOrder: true);
        body.RootElement.GetProperty("version").GetInt64().ShouldBe(5);
        body.RootElement.GetProperty("remake").GetInt32().ShouldBe(1);
        order.GetPendingEvents().OfType<OrderRemakeRequested>().ShouldHaveSingleItem();
        A.CallTo(() => factory.FakeRepository.Save(order)).MustHaveHappenedOnceExactly();
    }

    [Fact]
    public async Task Remake_PlacedOrder_ReturnsConflictProblem()
    {
        var order = PlacedOrder();
        A.CallTo(() => factory.FakeRepository.GetById<Order>(order.Id, 3)).Returns(order);
        using var client = factory.CreateClient();

        using var response = await client.PostAsJsonAsync(Route, new { OrderId = order.Id, Version = 3 });

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        var problem = await ReadProblem(response);
        problem.Type.ShouldBe("https://tools.ietf.org/html/rfc9110#section-15.5.10");
        problem.Detail.ShouldBe($"Cannot remake order '{order.Id}' before it is prepared or after it is canceled.");
        A.CallTo(() => factory.FakeRepository.Save(order)).MustNotHaveHappened();
    }

    [Fact]
    public async Task Remake_ChangedBySomeoneElse_ReturnsVersionConflictProblem()
    {
        var id = Guid.NewGuid();
        A.CallTo(() => factory.FakeRepository.GetById<Order>(id, 3)).ThrowsAsync(new AggregateConflictException(typeof(Order), id));
        using var client = factory.CreateClient();

        using var response = await client.PostAsJsonAsync(Route, new { OrderId = id, Version = 3 });

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        var problem = await ReadProblem(response);
        problem.Type.ShouldBe("/problems/version-conflict");
    }

    [Fact]
    public async Task Remake_WithoutVersion_ReturnsBadRequestProblem()
    {
        var id = Guid.NewGuid();
        using var client = factory.CreateClient();

        using var response = await client.PostAsJsonAsync(Route, new { OrderId = id });

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        await ReadProblem(response);
        A.CallTo(() => factory.FakeRepository.GetById<Order>(id, A<long>._)).MustNotHaveHappened();
    }

    [Fact]
    public async Task Remake_UnknownOrder_ReturnsNotFoundProblem()
    {
        var id = Guid.NewGuid();
        A.CallTo(() => factory.FakeRepository.GetById<Order>(id, 3)).Returns(Task.FromResult<Order>(null!));
        using var client = factory.CreateClient();

        using var response = await client.PostAsJsonAsync(Route, new { OrderId = id, Version = 3 });

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        var problem = await ReadProblem(response);
        problem.Detail.ShouldBe($"Order '{id}' was not found.");
    }

    private static Order PlacedOrder()
    {
        var now = DateTimeOffset.UtcNow;
        var order = new Order(Guid.NewGuid(), "cashier-1", now);
        order.AddItem(new OrderItem(Guid.NewGuid(), "Latte", 1, 4m));
        order.PlaceOrder(new Customer("Ana"), now);
        return order;
    }

    private static Order ReadyOrder()
    {
        var order = PlacedOrder();
        var now = DateTimeOffset.UtcNow;
        order.Complete(now, remake: 0);
        order.RecordPayment(order.RequestCharge(new PaymentToken("tok_approve"), now).Charge, new PaymentResult.Approved("ref-1"), now);
        return order;
    }

    private static async Task<ProblemDetails> ReadProblem(HttpResponseMessage response)
    {
        (response.Content.Headers.ContentType?.MediaType).ShouldBe("application/problem+json");
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        problem.ShouldNotBeNull();
        problem.Status.ShouldBe((int)response.StatusCode);
        return problem;
    }
}
