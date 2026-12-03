using NCafe.Admin.Domain.Events;
using NCafe.Admin.Domain.ReadModels;
using NCafe.Core.Projections;

namespace NCafe.Admin.Worker.Projections;

public class ProductProjectionService : BackgroundService
{
    private readonly IProjectionService<Product> _projectionService;

    public ProductProjectionService(IProjectionService<Product> projectionService)
    {
        _projectionService = projectionService;

        projectionService.OnCreate<ProductCreated>(@event => new Product
        {
            Id = @event.Id,
            Name = @event.Name,
            Description = @event.Description,
            Price = @event.Price
        });

        projectionService.OnUpdate<ProductChanged>(
            @event => @event.Id,
            (@event, product) =>
            {
                product.Name = @event.Name;
                product.Description = @event.Description;
                product.Price = @event.Price;
            });

        projectionService.OnUpdate<ProductDeleted>(
            product => product.Id,
            (@event, product) => product.IsDeleted = true);


    }

    protected override Task ExecuteAsync(CancellationToken stoppingToken) => _projectionService.Run(stoppingToken);
}
