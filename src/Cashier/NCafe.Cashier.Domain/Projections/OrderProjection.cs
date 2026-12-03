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
        PlacedAt = @event.PlacedAt,
    };
}
