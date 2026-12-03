using FakeItEasy;
using NCafe.Cashier.Domain.ReadModels;
using Shouldly;
using System.Net;
using System.Text.Json;

namespace NCafe.Cashier.Api.Tests;

public class GetOrdersTests(CashierWebApplicationFactory<Program> factory) : IClassFixture<CashierWebApplicationFactory<Program>>
{
    [Fact]
    public async Task GetOrders_ReturnsEachOrderWithItsStatusByNameAndItsVersion()
    {
        const string placedAt = "2026-12-03T10:00:00.1234567+00:00";
        const string paidAt = "2026-12-03T10:01:00.7654321+00:00";
        var id = Guid.NewGuid();
        var declinedId = Guid.NewGuid();
        var latte = Guid.NewGuid();
        A.CallTo(() => factory.FakeOrderRepository.GetAll()).Returns(
        [
            new Order
            {
                Id = id,
                Version = 4,
                CustomerName = "Ana",
                Items = [new OrderLine { ProductId = latte, Name = "Latte", Quantity = 2, UnitPrice = 4.5m }],
                Total = 9m,
                Status = OrderStatus.Preparing,
                Payment = PaymentStatus.Paid,
                PaidAt = DateTimeOffset.Parse(paidAt),
                PlacedAt = DateTimeOffset.Parse(placedAt),
            },
            new Order
            {
                Id = declinedId,
                Version = 3,
                CustomerName = "Ben",
                Items = [new OrderLine { ProductId = latte, Name = "Latte", Quantity = 1, UnitPrice = 4.5m }],
                Total = 4.5m,
                Status = OrderStatus.Placed,
                Payment = PaymentStatus.Declined,
                PaymentDeclineReason = "Card declined (test card).",
                PlacedAt = DateTimeOffset.Parse(placedAt),
            },
        ]);
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/orders");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var orders = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var listed = orders.RootElement.EnumerateArray().ToArray();
        listed.Length.ShouldBe(2);
        var order = listed[0];
        order.GetProperty("id").GetGuid().ShouldBe(id);
        order.GetProperty("version").GetInt64().ShouldBe(4);
        order.GetProperty("customerName").GetString().ShouldBe("Ana");
        var line = order.GetProperty("items").EnumerateArray().ShouldHaveSingleItem();
        line.GetProperty("productId").GetGuid().ShouldBe(latte);
        line.GetProperty("name").GetString().ShouldBe("Latte");
        line.GetProperty("quantity").GetInt32().ShouldBe(2);
        line.GetProperty("unitPrice").GetDecimal().ShouldBe(4.5m);
        order.GetProperty("total").GetDecimal().ShouldBe(9m);
        var status = order.GetProperty("status");
        status.ValueKind.ShouldBe(JsonValueKind.String);
        status.GetString().ShouldBe("Preparing");
        order.GetProperty("placedAt").GetString().ShouldBe(placedAt);
        var payment = order.GetProperty("payment");
        payment.ValueKind.ShouldBe(JsonValueKind.String);
        payment.GetString().ShouldBe("Paid");
        order.GetProperty("paidAt").GetString().ShouldBe(paidAt);
        order.GetProperty("paymentDeclineReason").ValueKind.ShouldBe(JsonValueKind.Null);

        var declined = listed[1];
        declined.GetProperty("id").GetGuid().ShouldBe(declinedId);
        declined.GetProperty("payment").GetString().ShouldBe("Declined");
        declined.GetProperty("paidAt").ValueKind.ShouldBe(JsonValueKind.Null);
        declined.GetProperty("paymentDeclineReason").GetString().ShouldBe("Card declined (test card).");
    }

    [Fact]
    public async Task GetOrders_ReturnsACanceledOrderWithItsTimeRefundStatusAndReason()
    {
        const string canceledAt = "2026-12-03T10:02:00.1234567+00:00";
        var id = Guid.NewGuid();
        A.CallTo(() => factory.FakeOrderRepository.GetAll()).Returns(
        [
            new Order
            {
                Id = id,
                Version = 6,
                CustomerName = "Ana",
                Items = [new OrderLine { ProductId = Guid.NewGuid(), Name = "Latte", Quantity = 1, UnitPrice = 4.5m }],
                Total = 4.5m,
                Status = OrderStatus.Canceled,
                Payment = PaymentStatus.RefundFailed,
                RefundFailureReason = "Refund failed (test card).",
                PlacedAt = DateTimeOffset.Parse("2026-12-03T10:00:00+00:00"),
                CanceledAt = DateTimeOffset.Parse(canceledAt),
            },
        ]);
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/orders");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var orders = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var order = orders.RootElement.EnumerateArray().ShouldHaveSingleItem();
        order.GetProperty("id").GetGuid().ShouldBe(id);
        order.GetProperty("status").GetString().ShouldBe("Canceled");
        order.GetProperty("payment").GetString().ShouldBe("RefundFailed");
        order.GetProperty("refundFailureReason").GetString().ShouldBe("Refund failed (test card).");
        order.GetProperty("canceledAt").GetString().ShouldBe(canceledAt);
    }
}
