using NCafe.Core.ReadModels;
using System.Text.Json.Serialization;

namespace NCafe.Cashier.Domain.ReadModels;

// The type name determines the '$ce-order' category stream and the 'cashier:order' Redis key.
public sealed class Order : AggregateReadModel
{
    public string CustomerName { get; set; }
    public OrderLine[] Items { get; set; }
    public decimal Total { get; set; }
    public OrderStatus Status { get; set; }
    public PaymentStatus Payment { get; set; }
    public DateTimeOffset? PaidAt { get; set; }
    public string PaymentDeclineReason { get; set; }
    public DateTimeOffset PlacedAt { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
    public DateTimeOffset? CanceledAt { get; set; }
    public string RefundFailureReason { get; set; }
    public int Remake { get; set; }

    // A method, so it is never stored or sent. Contract with refundDue in src/UI/NCafe.Web/src/features/cashier/orders.ts.
    public bool OwesRefund() => Status == OrderStatus.Canceled && Payment is PaymentStatus.Paid or PaymentStatus.RefundFailed;
}

public sealed class OrderLine
{
    public Guid ProductId { get; set; }
    public string Name { get; set; }
    public int Quantity { get; set; }
    public decimal UnitPrice { get; set; }
}

// Redis, HTTP and the SPA use these declared names, so a new value is appended.
[JsonConverter(typeof(JsonStringEnumConverter<OrderStatus>))]
public enum OrderStatus
{
    Placed,
    Preparing,
    Completed,
    HandedOver,
    Canceled,
}

// Redis, HTTP and the SPA use these declared names, so a new value is appended.
[JsonConverter(typeof(JsonStringEnumConverter<PaymentStatus>))]
public enum PaymentStatus
{
    Unpaid,
    Declined,
    Paid,
    RefundFailed,
    Refunded,
}
