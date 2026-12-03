using FakeItEasy;
using NCafe.Cashier.Domain.ReadModels;
using Shouldly;
using System.Net;
using System.Text.Json;

namespace NCafe.Cashier.Api.Tests;

public class GetReadyOrdersTests(CashierWebApplicationFactory<Program> factory) : IClassFixture<CashierWebApplicationFactory<Program>>
{
    [Fact]
    public async Task GetReadyOrders_ReturnsReadyOrdersWithNameItemsAndVersion()
    {
        const string placedAt = "2026-12-03T10:00:00+10:00";
        const string paidAt = "2026-12-03T10:02:00+10:00";
        const string completedAt = "2026-12-03T10:05:00.1234567+10:00";
        var id = Guid.NewGuid();
        var latte = Guid.NewGuid();
        A.CallTo(() => factory.FakeOrderRepository.GetAll()).Returns(
        [
            new Order { Id = Guid.NewGuid(), Status = OrderStatus.Preparing },
            new Order
            {
                Id = id,
                Version = 4,
                CustomerName = "Ana",
                Items = [new OrderLine { ProductId = latte, Name = "Latte", Quantity = 2, UnitPrice = 4.5m }],
                Total = 9m,
                Status = OrderStatus.Completed,
                Payment = PaymentStatus.Paid,
                PaidAt = DateTimeOffset.Parse(paidAt),
                PlacedAt = DateTimeOffset.Parse(placedAt),
                CompletedAt = DateTimeOffset.Parse(completedAt),
            },
        ]);
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/orders/ready");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var orders = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var order = orders.RootElement.EnumerateArray().ShouldHaveSingleItem();
        order.GetProperty("id").GetGuid().ShouldBe(id);
        order.GetProperty("version").GetInt64().ShouldBe(4);
        order.GetProperty("customerName").GetString().ShouldBe("Ana");
        var line = order.GetProperty("items").EnumerateArray().ShouldHaveSingleItem();
        line.GetProperty("productId").GetGuid().ShouldBe(latte);
        line.GetProperty("name").GetString().ShouldBe("Latte");
        line.GetProperty("quantity").GetInt32().ShouldBe(2);
        line.GetProperty("unitPrice").GetDecimal().ShouldBe(4.5m);
        order.GetProperty("total").GetDecimal().ShouldBe(9m);
        order.GetProperty("status").GetString().ShouldBe("Completed");
        order.GetProperty("payment").GetString().ShouldBe("Paid");
        order.GetProperty("paidAt").GetString().ShouldBe(paidAt);
        order.GetProperty("placedAt").GetString().ShouldBe(placedAt);
        order.GetProperty("completedAt").GetString().ShouldBe(completedAt);
    }
}
