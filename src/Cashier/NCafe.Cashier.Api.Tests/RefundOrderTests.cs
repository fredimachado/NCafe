using FakeItEasy;
using Microsoft.AspNetCore.Mvc;
using NCafe.Cashier.Api.Payments;
using NCafe.Cashier.Domain.Entities;
using NCafe.Cashier.Domain.Payments;
using NCafe.Cashier.Domain.ValueObjects;
using Shouldly;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace NCafe.Cashier.Api.Tests;

public class RefundOrderTests(CashierWebApplicationFactory<Program> factory) : IClassFixture<CashierWebApplicationFactory<Program>>
{
    private const string Route = "/orders/refund";

    [Fact]
    public async Task Refund_NotCanceled_ReturnsConflictProblem()
    {
        var order = PlacedOrder();
        A.CallTo(() => factory.FakeRepository.GetById<Order>(order.Id, 3)).Returns(order);
        using var client = factory.CreateClient();

        using var response = await client.PostAsJsonAsync(Route, new { OrderId = order.Id, Version = 3 });

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        var problem = await ReadProblem(response);
        problem.Type.ShouldBe("https://tools.ietf.org/html/rfc9110#section-15.5.10");
        problem.Detail.ShouldBe($"Cannot refund order '{order.Id}' unless it is canceled.");
        RefundsFor(order.Id).MustNotHaveHappened();
        A.CallTo(() => factory.FakeRepository.Save(order)).MustNotHaveHappened();
    }

    // The order was paid with the refund-failing test card and the real fake failed its first refund; the retry is
    // attempt 2, which the fake approves.
    [Fact]
    public async Task Refund_AfterTheFirstRefundOfARefundFailingCardFailed_ReturnsRefunded()
    {
        var gateway = new FakePaymentGateway();
        var now = DateTimeOffset.UtcNow;
        var order = PlacedOrder();
        var requested = order.RequestCharge(new PaymentToken(FakePaymentGateway.RefundFailingToken), now);
        order.RecordPayment(requested.Charge, await gateway.Charge(requested.ToRequest(), CancellationToken.None), now);
        order.Cancel(now);
        var first = order.RefundFor();
        order.RecordRefund(first, await gateway.Refund(
            new RefundRequest(first.IdempotencyKey, first.Attempt, first.ChargeReference, first.Amount), CancellationToken.None), now);
        order.RefundFailureReason.ShouldBe(FakePaymentGateway.RefundFailureReason);
        A.CallTo(() => factory.FakeRepository.GetById<Order>(order.Id, 6)).Returns(order);
        A.CallTo(() => factory.FakeRepository.Save(order)).Returns(7L);
        using var client = factory.CreateClient();

        using var response = await client.PostAsJsonAsync(Route, new { OrderId = order.Id, Version = 6 });

        response.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        body.RootElement.GetProperty("version").GetInt64().ShouldBe(7);
        body.RootElement.GetProperty("payment").GetString().ShouldBe("Refunded");
        body.RootElement.GetProperty("refundFailureReason").ValueKind.ShouldBe(JsonValueKind.Null);
        RefundsFor(order.Id).MustHaveHappenedOnceExactly();
    }

    // The factory and its gateway are shared by every test in this class, so a refund is matched by its order's key.
    private FakeItEasy.Configuration.IReturnValueArgumentValidationConfiguration<Task<RefundResult>> RefundsFor(Guid orderId) =>
        A.CallTo(() => factory.PaymentGateway.Refund(
            A<RefundRequest>.That.Matches(r => r.IdempotencyKey.StartsWith($"{orderId:N}-")), A<CancellationToken>._));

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
