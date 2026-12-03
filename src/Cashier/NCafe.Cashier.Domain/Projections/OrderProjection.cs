using NCafe.Cashier.Domain.Events;
using NCafe.Cashier.Domain.ReadModels;
using NCafe.Core.Projections;

namespace NCafe.Cashier.Domain.Projections;

public static class OrderProjection
{
    public static void Register(IProjectionService<Order> projection)
    {
        // The view starts at placement. Every event after that must advance the view's version.
        projection.OnCreate<OrderPlaced>(Placed);
        projection.OnUpdate<OrderPreparationStarted>(@event => @event.Id, (_, order) => order.Status = OrderStatus.Preparing);
        projection.OnUpdate<OrderCompleted>(@event => @event.Id, (@event, order) =>
        {
            order.Status = OrderStatus.Completed;
            order.CompletedAt = @event.CompletedAt;
        });
        projection.OnUpdate<OrderHandedOver>(@event => @event.Id, (_, order) => order.Status = OrderStatus.HandedOver);
        projection.OnUpdate<OrderPaid>(@event => @event.Id, (@event, order) =>
        {
            order.Payment = PaymentStatus.Paid;
            order.PaidAt = @event.PaidAt;
            order.PaymentDeclineReason = null;
        });
        projection.OnUpdate<OrderPaymentDeclined>(@event => @event.Id, (@event, order) =>
        {
            order.Payment = PaymentStatus.Declined;
            order.PaymentDeclineReason = @event.Reason;
        });
        // Changes no field, but must be mapped: only a mapped event moves the view's version, and a view one revision
        // behind the stream makes the screen's next write a version conflict.
        projection.OnUpdate<OrderChargeRequested>(@event => @event.Id, (_, _) => { });
        projection.OnUpdate<OrderCanceled>(@event => @event.Id, (@event, order) =>
        {
            order.Status = OrderStatus.Canceled;
            order.CanceledAt = @event.CanceledAt;
        });
        projection.OnUpdate<OrderRemakeRequested>(@event => @event.Id, (@event, order) =>
        {
            order.Status = OrderStatus.Placed;
            order.Remake = @event.Remake;
            // GetReadyOrders reads it; the remake's OrderCompleted sets it again.
            order.CompletedAt = null;
        });
        projection.OnUpdate<OrderRefunded>(@event => @event.Id, (_, order) =>
        {
            order.Payment = PaymentStatus.Refunded;
            order.RefundFailureReason = null;
        });
        projection.OnUpdate<OrderRefundFailed>(@event => @event.Id, (@event, order) =>
        {
            order.Payment = PaymentStatus.RefundFailed;
            order.RefundFailureReason = @event.Reason;
        });
        // OrderAbandoned is a cart event: a cart never reaches the view.
    }

    private static Order Placed(OrderPlaced @event) => new()
    {
        Id = @event.Id,
        CustomerName = @event.Customer.Name,
        Items = [.. @event.Items.Select(item => new OrderLine
        {
            ProductId = item.ProductId,
            Name = item.Name,
            Quantity = item.Quantity,
            UnitPrice = item.Price,
        })],
        Total = @event.Total,
        Status = OrderStatus.Placed,
        Payment = PaymentStatus.Unpaid,
        PlacedAt = @event.PlacedAt,
    };
}
