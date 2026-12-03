using NCafe.Barista.Domain.Events;
using NCafe.Barista.Domain.ReadModels;
using NCafe.Core.Projections;

namespace NCafe.Barista.Worker.Projections;

public class BaristaOrderProjectionService : BackgroundService
{
    private readonly IProjectionService<BaristaOrder> _projectionService;

    public BaristaOrderProjectionService(IProjectionService<BaristaOrder> projectionService)
    {
        _projectionService = projectionService;

        projectionService.OnCreate<OrderPlaced>(@event => new BaristaOrder
        {
            Id = @event.Id,
            CustomerName = @event.Customer,
            OrderPlacedAt = @event.OrderPlacedAt,
            Items = @event.OrderItems.Select(item => new BaristaOrderItem
            {
                Name = item.Name,
                Quantity = item.Quantity,
            }).ToArray()
        });

        // Required for the version too: an event without a handler does not advance the read model's version, so every
        // reload after a start would carry a stale version and Complete would answer 409.
        projectionService.OnUpdate<OrderPreparationStarted>(
            order => order.Id,
            (@event, order) => order.PreparationStartedAt = @event.PreparationStartedAt);

        projectionService.OnUpdate<OrderPrepared>(
            order => order.Id,
            (@event, order) =>
            {
                order.IsCompleted = true;
                order.OrderPreparedAt = @event.OrderPreparedAt;
            });

        projectionService.OnUpdate<OrderCanceled>(
            order => order.Id,
            (@event, order) =>
            {
                order.IsCanceled = true;
                order.CanceledAt = @event.CanceledAt;
            });

        projectionService.OnUpdate<OrderRemakeRequested>(
            order => order.Id,
            (@event, order) =>
            {
                order.Remake = @event.Remake;
                order.IsCompleted = false;
                order.PreparationStartedAt = null;
                order.OrderPreparedAt = null;
            });
    }

    protected override Task ExecuteAsync(CancellationToken stoppingToken) => _projectionService.Run(stoppingToken);
}
