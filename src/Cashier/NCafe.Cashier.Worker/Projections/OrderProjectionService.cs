using NCafe.Cashier.Domain.Projections;
using NCafe.Cashier.Domain.ReadModels;
using NCafe.Core.Projections;

namespace NCafe.Cashier.Worker.Projections;

public sealed class OrderProjectionService : BackgroundService
{
    private readonly IProjectionService<Order> _projectionService;

    public OrderProjectionService(IProjectionService<Order> projectionService)
    {
        _projectionService = projectionService;
        OrderProjection.Register(projectionService);
    }

    protected override Task ExecuteAsync(CancellationToken stoppingToken) => _projectionService.Run(stoppingToken);
}
