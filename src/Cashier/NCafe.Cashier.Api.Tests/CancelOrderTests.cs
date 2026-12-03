using FakeItEasy;
using Microsoft.AspNetCore.Mvc;
using NCafe.Cashier.Domain.Entities;
using NCafe.Cashier.Domain.Payments;
using NCafe.Cashier.Domain.ValueObjects;
using NCafe.Core.Exceptions;
using Shouldly;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace NCafe.Cashier.Api.Tests;

public class CancelOrderTests(CashierWebApplicationFactory<Program> factory) : IClassFixture<CashierWebApplicationFactory<Program>>
{
    private const string Route = "/orders/cancel";

    [Fact]
    public async Task Cancel_PaidOrder_ReturnsAcceptedWithTheVersionAndRefunded()
    {
        var order = PlacedOrder();
        var requested = order.RequestCharge(new PaymentToken("tok_approve"), DateTimeOffset.UtcNow);
        order.RecordPayment(requested.Charge, new PaymentResult.Approved($"fake-{requested.Charge.IdempotencyKey}"), DateTimeOffset.UtcNow);
        A.CallTo(() => factory.FakeRepository.GetById<Order>(order.Id, 3)).Returns(order);
        A.CallTo(() => factory.FakeRepository.Save(order)).ReturnsNextFromSequence(4L, 5L);
        using var client = factory.CreateClient();

        using var response = await client.PostAsJsonAsync(Route, new { OrderId = order.Id, Version = 3 });

        response.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        body.RootElement.GetProperty("version").GetInt64().ShouldBe(5);
        body.RootElement.GetProperty("payment").GetString().ShouldBe("Refunded");
        body.RootElement.GetProperty("refundFailureReason").ValueKind.ShouldBe(JsonValueKind.Null);
        A.CallTo(() => factory.PaymentGateway.Refund(
                A<RefundRequest>.That.Matches(r => r.IdempotencyKey == $"{order.Id:N}-refund-1" && r.Amount == 4m),
                A<CancellationToken>._))
            .MustHaveHappenedOnceExactly();
        order.Status.ShouldBe(OrderStatus.Canceled);
    }

    // The order's last event is a charge request whose answer was never stored: the cancel asks the real fake again
    // under the stored key and token, records the approval, cancels, and refunds it.
    [Fact]
    public async Task Cancel_OrderWithAnUnresolvedCharge_ReturnsAcceptedAndRefunded()
    {
        var order = PlacedOrder();
        order.RequestCharge(new PaymentToken("tok_approve"), DateTimeOffset.UtcNow);
        A.CallTo(() => factory.FakeRepository.GetById<Order>(order.Id, 3)).Returns(order);
        A.CallTo(() => factory.FakeRepository.Save(order)).ReturnsNextFromSequence(4L, 5L);
        using var client = factory.CreateClient();

        using var response = await client.PostAsJsonAsync(Route, new { OrderId = order.Id, Version = 3 });

        response.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        body.RootElement.GetProperty("version").GetInt64().ShouldBe(5);
        body.RootElement.GetProperty("payment").GetString().ShouldBe("Refunded");
        A.CallTo(() => factory.PaymentGateway.Charge(
                A<PaymentRequest>.That.Matches(r => r.IdempotencyKey == $"{order.Id:N}-1" && r.Token.Value == "tok_approve"),
                A<CancellationToken>._))
            .MustHaveHappenedOnceExactly();
        A.CallTo(() => factory.PaymentGateway.Refund(
                A<RefundRequest>.That.Matches(r => r.IdempotencyKey == $"{order.Id:N}-refund-1" && r.ChargeReference == $"fake-{order.Id:N}-1"),
                A<CancellationToken>._))
            .MustHaveHappenedOnceExactly();
    }

    [Fact]
    public async Task Cancel_HandedOverOrder_ReturnsConflictProblem()
    {
        var order = PlacedOrder();
        var now = DateTimeOffset.UtcNow;
        order.Complete(now, remake: 0);
        order.RecordPayment(order.RequestCharge(new PaymentToken("tok_approve"), now).Charge, new PaymentResult.Approved("ref-1"), now);
        order.HandOver(now);
        A.CallTo(() => factory.FakeRepository.GetById<Order>(order.Id, 3)).Returns(order);
        using var client = factory.CreateClient();

        using var response = await client.PostAsJsonAsync(Route, new { OrderId = order.Id, Version = 3 });

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        var problem = await ReadProblem(response);
        problem.Type.ShouldBe("https://tools.ietf.org/html/rfc9110#section-15.5.10");
        problem.Detail.ShouldBe($"Cannot cancel order '{order.Id}' after it was handed over.");
        A.CallTo(() => factory.FakeRepository.Save(order)).MustNotHaveHappened();
    }

    [Fact]
    public async Task Cancel_ChangedBySomeoneElse_ReturnsVersionConflictProblem()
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
    public async Task Cancel_WithoutVersion_ReturnsBadRequestProblem()
    {
        var id = Guid.NewGuid();
        using var client = factory.CreateClient();

        using var response = await client.PostAsJsonAsync(Route, new { OrderId = id });

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        await ReadProblem(response);
        A.CallTo(() => factory.FakeRepository.GetById<Order>(id, A<long>._)).MustNotHaveHappened();
    }

    [Fact]
    public async Task Cancel_UnknownOrder_ReturnsNotFoundProblem()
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

    private static async Task<ProblemDetails> ReadProblem(HttpResponseMessage response)
    {
        (response.Content.Headers.ContentType?.MediaType).ShouldBe("application/problem+json");
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        problem.ShouldNotBeNull();
        problem.Status.ShouldBe((int)response.StatusCode);
        return problem;
    }
}
