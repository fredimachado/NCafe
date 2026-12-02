using MediatR;
using Microsoft.Extensions.Logging;
using NCafe.Barista.Domain.Entities;
using NCafe.Core.Exceptions;
using NCafe.Core.Repositories;

namespace NCafe.Barista.Domain.Commands;

public record PlaceOrder(Guid Id, OrderItem[] OrderItems, string Customer) : IRequest<PlaceOrderResult>;
public record OrderItem(Guid ProductId, string Name, int Quantity, decimal Price);

public enum PlaceOrderResult
{
    Placed,
    AlreadyPlaced
}

internal sealed class PlaceOrderHandler(IRepository repository, ILogger<PlaceOrderHandler> logger)
    : IRequestHandler<PlaceOrder, PlaceOrderResult>
{
    private readonly IRepository _repository = repository;

    public async Task<PlaceOrderResult> Handle(PlaceOrder command, CancellationToken cancellationToken)
    {
        var order = new BaristaOrder(
            command.Id,
            command.OrderItems.Select(i => new ValueObjects.OrderItem(i.ProductId, i.Name, i.Quantity, i.Price)).ToArray(),
            command.Customer);

        try
        {
            await _repository.Save(order);
            return PlaceOrderResult.Placed;
        }
        catch (AggregateConflictException)
        {
            // A new BaristaOrder always appends with NoStream, so a conflict means this order id is already stored.
            logger.LogInformation("Order {OrderId} was already placed; ignoring the duplicate.", command.Id);
            return PlaceOrderResult.AlreadyPlaced;
        }
    }
}
