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

namespace NCafe.Cashier.Api.Tests;

public class HandOverOrderTests(CashierWebApplicationFactory<Program> factory) : IClassFixture<CashierWebApplicationFactory<Program>>
{
    private const string Route = "/orders/hand-over";

    [Fact]
    public async Task HandOver_ReadyOrder_SavesItHandedOverAndReturnsAccepted()
    {
        var order = PlacedOrder();
        var now = DateTimeOffset.UtcNow;
        order.Complete(now, remake: 0);
        order.RecordPayment(order.RequestCharge(new PaymentToken("tok_approve"), now).Charge, new PaymentResult.Approved("ref-1"), now);
        A.CallTo(() => factory.FakeRepository.GetById<Order>(order.Id, 4)).Returns(order);
        A.CallTo(() => factory.FakeRepository.GetById<Order>(order.Id, 5)).Returns(order);
        // The factory's strict broker fake fails the request if it tries to publish.
        using var client = factory.CreateClient();

        using var response = await client.PostAsJsonAsync(Route, new { OrderId = order.Id, Version = 4 });

        response.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        (await response.Content.ReadAsStringAsync()).ShouldBeEmpty();
        order.Status.ShouldBe(OrderStatus.HandedOver);

        using var repeat = await client.PostAsJsonAsync(Route, new { OrderId = order.Id, Version = 5 });

        repeat.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        (await repeat.Content.ReadAsStringAsync()).ShouldBeEmpty();
        A.CallTo(() => factory.FakeRepository.Save(order)).MustHaveHappenedOnceExactly();
        order.GetPendingEvents().OfType<OrderHandedOver>().ShouldHaveSingleItem();
    }

    [Fact]
    public async Task HandOver_UnknownOrder_ReturnsNotFoundProblem()
    {
        var id = Guid.NewGuid();
        A.CallTo(() => factory.FakeRepository.GetById<Order>(id, 3)).Returns(Task.FromResult<Order>(null!));
        using var client = factory.CreateClient();

        using var response = await client.PostAsJsonAsync(Route, new { OrderId = id, Version = 3 });

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        var problem = await ReadProblem(response);
        problem.Detail.ShouldBe($"Order '{id}' was not found.");
    }

    [Fact]
    public async Task HandOver_OrderNotReady_ReturnsConflictProblem()
    {
        var order = PlacedOrder();
        order.StartPreparation(DateTimeOffset.UtcNow, remake: 0);
        A.CallTo(() => factory.FakeRepository.GetById<Order>(order.Id, 3)).Returns(order);
        using var client = factory.CreateClient();

        using var response = await client.PostAsJsonAsync(Route, new { OrderId = order.Id, Version = 3 });

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        var problem = await ReadProblem(response);
        problem.Type.ShouldBe("https://tools.ietf.org/html/rfc9110#section-15.5.10");
        problem.Detail.ShouldBe($"Cannot hand over order '{order.Id}' before it is ready.");
        A.CallTo(() => factory.FakeRepository.Save(order)).MustNotHaveHappened();
    }

    [Fact]
    public async Task HandOver_AfterARemake_ReturnsConflictProblem()
    {
        var order = PlacedOrder();
        var now = DateTimeOffset.UtcNow;
        order.Complete(now, remake: 0);
        order.RecordPayment(order.RequestCharge(new PaymentToken("tok_approve"), now).Charge, new PaymentResult.Approved("ref-1"), now);
        order.RequestRemake(now);
        A.CallTo(() => factory.FakeRepository.GetById<Order>(order.Id, 3)).Returns(order);
        using var client = factory.CreateClient();

        using var response = await client.PostAsJsonAsync(Route, new { OrderId = order.Id, Version = 3 });

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        var problem = await ReadProblem(response);
        problem.Type.ShouldBe("https://tools.ietf.org/html/rfc9110#section-15.5.10");
        problem.Detail.ShouldBe($"Cannot hand over order '{order.Id}' before it is ready.");
        A.CallTo(() => factory.FakeRepository.Save(order)).MustNotHaveHappened();
    }

    [Fact]
    public async Task HandOver_UnpaidReadyOrder_ReturnsConflictProblem()
    {
        var order = PlacedOrder();
        order.Complete(DateTimeOffset.UtcNow, remake: 0);
        A.CallTo(() => factory.FakeRepository.GetById<Order>(order.Id, 3)).Returns(order);
        using var client = factory.CreateClient();

        using var response = await client.PostAsJsonAsync(Route, new { OrderId = order.Id, Version = 3 });

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        var problem = await ReadProblem(response);
        problem.Type.ShouldBe("https://tools.ietf.org/html/rfc9110#section-15.5.10");
        problem.Detail.ShouldBe($"Cannot hand over order '{order.Id}' before it is paid.");
        A.CallTo(() => factory.FakeRepository.Save(order)).MustNotHaveHappened();
    }

    [Fact]
    public async Task HandOver_ChangedBySomeoneElse_ReturnsVersionConflictProblem()
    {
        var id = Guid.NewGuid();
        A.CallTo(() => factory.FakeRepository.GetById<Order>(id, 3))
            .ThrowsAsync(new AggregateConflictException(typeof(Order), id));
        using var client = factory.CreateClient();

        using var response = await client.PostAsJsonAsync(Route, new { OrderId = id, Version = 3 });

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        var problem = await ReadProblem(response);
        problem.Type.ShouldBe("/problems/version-conflict");
    }

    [Fact]
    public async Task HandOver_WithoutVersion_ReturnsBadRequestProblem()
    {
        var id = Guid.NewGuid();
        using var client = factory.CreateClient();

        using var response = await client.PostAsJsonAsync(Route, new { OrderId = id });

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        await ReadProblem(response);
        A.CallTo(() => factory.FakeRepository.GetById<Order>(id, A<long>._)).MustNotHaveHappened();
    }

    private static Order PlacedOrder()
    {
        var now = DateTimeOffset.UtcNow;
        var order = new Order(Guid.NewGuid(), "cashier-1", now);
        order.AddItem(new OrderItem(Guid.NewGuid(), "Latte", 1, 4m));
        order.PlaceOrder(new Customer("Ana"), now);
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
