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

public class PayForOrderTests(CashierWebApplicationFactory<Program> factory) : IClassFixture<CashierWebApplicationFactory<Program>>
{
    private const string Route = "/orders/pay";
    private const string InvalidTokenDetail = "A payment token of at most 100 characters is required.";

    [Fact]
    public async Task Pay_PlacedOrder_ReturnsAcceptedWithTheNewVersionAndPaid()
    {
        var order = PlacedOrder();
        A.CallTo(() => factory.FakeRepository.GetById<Order>(order.Id, 3)).Returns(order);
        A.CallTo(() => factory.FakeRepository.Save(order)).Returns(4L);
        using var client = factory.CreateClient();

        using var response = await client.PostAsJsonAsync(Route, new { OrderId = order.Id, Version = 3, PaymentToken = "tok_approve" });

        response.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        body.RootElement.GetProperty("declineReason").ValueKind.ShouldBe(JsonValueKind.Null);
        body.RootElement.GetProperty("version").GetInt64().ShouldBe(4);
        body.RootElement.GetProperty("payment").GetString().ShouldBe("Paid");
        A.CallTo(() => factory.PaymentGateway.Charge(
                A<PaymentRequest>.That.Matches(r => r.IdempotencyKey == $"{order.Id:N}-1" && r.Amount == 4m), A<CancellationToken>._))
            .MustHaveHappenedOnceExactly();
        order.Payment.ShouldBe(PaymentStatus.Paid);
    }

    [Fact]
    public async Task Pay_WithTheDecliningTestCard_ReturnsAcceptedWithTheReason()
    {
        var order = PlacedOrder();
        A.CallTo(() => factory.FakeRepository.GetById<Order>(order.Id, 3)).Returns(order);
        A.CallTo(() => factory.FakeRepository.Save(order)).Returns(4L);
        using var client = factory.CreateClient();

        using var response = await client.PostAsJsonAsync(Route, new { OrderId = order.Id, Version = 3, PaymentToken = "tok_decline" });

        response.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        body.RootElement.GetProperty("version").GetInt64().ShouldBe(4);
        body.RootElement.GetProperty("payment").GetString().ShouldBe("Declined");
        body.RootElement.GetProperty("declineReason").GetString().ShouldBe("Card declined (test card).");
        order.Payment.ShouldBe(PaymentStatus.Declined);
    }

    [Fact]
    public async Task Pay_AlreadyPaid_ReturnsPaidAtTheSameVersion()
    {
        var order = PlacedOrder();
        order.RecordPayment(order.RequestCharge(new PaymentToken("tok_approve"), DateTimeOffset.UtcNow).Charge, new PaymentResult.Approved("ref-1"), DateTimeOffset.UtcNow);
        A.CallTo(() => factory.FakeRepository.GetById<Order>(order.Id, 5)).Returns(order);
        using var client = factory.CreateClient();

        using var response = await client.PostAsJsonAsync(Route, new { OrderId = order.Id, Version = 5, PaymentToken = "tok_approve" });

        response.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        body.RootElement.GetProperty("version").GetInt64().ShouldBe(5);
        body.RootElement.GetProperty("payment").GetString().ShouldBe("Paid");
        body.RootElement.GetProperty("declineReason").ValueKind.ShouldBe(JsonValueKind.Null);
        A.CallTo(() => factory.FakeRepository.Save(order)).MustNotHaveHappened();
        ChargesFor(order.Id).MustNotHaveHappened();
    }

    [Fact]
    public async Task Pay_ChangedBySomeoneElse_ReturnsVersionConflictProblem()
    {
        var id = Guid.NewGuid();
        A.CallTo(() => factory.FakeRepository.GetById<Order>(id, 3)).ThrowsAsync(new AggregateConflictException(typeof(Order), id));
        using var client = factory.CreateClient();

        using var response = await client.PostAsJsonAsync(Route, new { OrderId = id, Version = 3, PaymentToken = "tok_approve" });

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        var problem = await ReadProblem(response);
        problem.Type.ShouldBe("/problems/version-conflict");
        ChargesFor(id).MustNotHaveHappened();
    }

    [Fact]
    public async Task Pay_UnknownOrder_ReturnsNotFoundProblem()
    {
        var id = Guid.NewGuid();
        A.CallTo(() => factory.FakeRepository.GetById<Order>(id, 3)).Returns(Task.FromResult<Order>(null!));
        using var client = factory.CreateClient();

        using var response = await client.PostAsJsonAsync(Route, new { OrderId = id, Version = 3, PaymentToken = "tok_approve" });

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        var problem = await ReadProblem(response);
        problem.Detail.ShouldBe($"Order '{id}' was not found.");
        ChargesFor(id).MustNotHaveHappened();
    }

    [Fact]
    public async Task Pay_NewOrder_ReturnsConflictProblem()
    {
        var order = new Order(Guid.NewGuid(), "cashier-1", DateTimeOffset.UtcNow);
        order.AddItem(new OrderItem(Guid.NewGuid(), "Latte", 1, 4m));
        A.CallTo(() => factory.FakeRepository.GetById<Order>(order.Id, 3)).Returns(order);
        using var client = factory.CreateClient();

        using var response = await client.PostAsJsonAsync(Route, new { OrderId = order.Id, Version = 3, PaymentToken = "tok_approve" });

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        var problem = await ReadProblem(response);
        problem.Type.ShouldBe("https://tools.ietf.org/html/rfc9110#section-15.5.10");
        problem.Detail.ShouldBe($"Cannot take payment for order '{order.Id}' when it is not placed.");
        ChargesFor(order.Id).MustNotHaveHappened();
        A.CallTo(() => factory.FakeRepository.Save(order)).MustNotHaveHappened();
    }

    // A canceled order's money is being returned, so a repeat pay is refused even when the order was paid.
    [Fact]
    public async Task Pay_CanceledPaidOrder_ReturnsConflictProblem()
    {
        var order = PlacedOrder();
        order.RecordPayment(order.RequestCharge(new PaymentToken("tok_approve"), DateTimeOffset.UtcNow).Charge,
            new PaymentResult.Approved("ref-1"), DateTimeOffset.UtcNow);
        order.Cancel(DateTimeOffset.UtcNow);
        A.CallTo(() => factory.FakeRepository.GetById<Order>(order.Id, 5)).Returns(order);
        using var client = factory.CreateClient();

        using var response = await client.PostAsJsonAsync(Route, new { OrderId = order.Id, Version = 5, PaymentToken = "tok_approve" });

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        var problem = await ReadProblem(response);
        problem.Detail.ShouldBe($"Cannot take payment for order '{order.Id}' when it is not placed.");
        ChargesFor(order.Id).MustNotHaveHappened();
        A.CallTo(() => factory.FakeRepository.Save(order)).MustNotHaveHappened();
    }

    [Fact]
    public async Task Pay_WithoutVersion_ReturnsBadRequestProblem()
    {
        var id = Guid.NewGuid();
        using var client = factory.CreateClient();

        using var response = await client.PostAsJsonAsync(Route, new { OrderId = id, PaymentToken = "tok_approve" });

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        await ReadProblem(response);
        A.CallTo(() => factory.FakeRepository.GetById<Order>(id, A<long>._)).MustNotHaveHappened();
    }

    [Fact]
    public async Task Pay_WithoutPaymentToken_ReturnsBadRequestProblem()
    {
        var id = Guid.NewGuid();
        using var client = factory.CreateClient();

        using var response = await client.PostAsJsonAsync(Route, new { OrderId = id, Version = 3 });

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        var problem = await ReadProblem(response);
        problem.Detail.ShouldBe(InvalidTokenDetail);
        A.CallTo(() => factory.FakeRepository.GetById<Order>(id, A<long>._)).MustNotHaveHappened();
    }

    [Fact]
    public async Task Pay_WithATokenOfMaxLength_ReachesTheGateway()
    {
        var token = new string('a', 100);
        var order = PlacedOrder();
        A.CallTo(() => factory.FakeRepository.GetById<Order>(order.Id, 3)).Returns(order);
        A.CallTo(() => factory.FakeRepository.Save(order)).Returns(4L);
        using var client = factory.CreateClient();

        using var response = await client.PostAsJsonAsync(Route, new { OrderId = order.Id, Version = 3, PaymentToken = token });

        response.StatusCode.ShouldBe(HttpStatusCode.Accepted);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        body.RootElement.GetProperty("payment").GetString().ShouldBe("Paid");
        A.CallTo(() => factory.PaymentGateway.Charge(
                A<PaymentRequest>.That.Matches(r => r.IdempotencyKey == $"{order.Id:N}-1" && r.Token.Value == token), A<CancellationToken>._))
            .MustHaveHappenedOnceExactly();
    }

    [Fact]
    public async Task Pay_WithATokenOverMaxLength_ReturnsBadRequestWithoutChargingOrSaving()
    {
        var order = PlacedOrder();
        A.CallTo(() => factory.FakeRepository.GetById<Order>(order.Id, 3)).Returns(order);
        using var client = factory.CreateClient();

        using var response = await client.PostAsJsonAsync(Route, new { OrderId = order.Id, Version = 3, PaymentToken = new string('a', 101) });

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        var problem = await ReadProblem(response);
        problem.Detail.ShouldBe(InvalidTokenDetail);
        A.CallTo(() => factory.FakeRepository.GetById<Order>(order.Id, A<long>._)).MustNotHaveHappened();
        ChargesFor(order.Id).MustNotHaveHappened();
        A.CallTo(() => factory.FakeRepository.Save(order)).MustNotHaveHappened();
    }

    // The factory and its gateway are shared by every test in this class, so a charge is matched by its order's key.
    private FakeItEasy.Configuration.IReturnValueArgumentValidationConfiguration<Task<PaymentResult>> ChargesFor(Guid orderId) =>
        A.CallTo(() => factory.PaymentGateway.Charge(
            A<PaymentRequest>.That.Matches(r => r.IdempotencyKey.StartsWith($"{orderId:N}-")), A<CancellationToken>._));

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
