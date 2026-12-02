using MediatR;
using Microsoft.Extensions.Logging;
using NCafe.Barista.Domain.Entities;
using NCafe.Core.Exceptions;
using NCafe.Core.Repositories;

namespace NCafe.Barista.Domain.Commands;

public record PlaceOrder(Guid Id, OrderItem[] OrderItems, string Customer) : IRequest<PlaceOrderResult>;
public record OrderItem(Guid ProductId, string Name, int Quantity, decimal Price);

// Closed: the private constructor lets only the nested records derive, so these two cases are all there is.
public abstract record PlaceOrderResult
{
    private PlaceOrderResult() { }

    // Version is the new order's stream revision, which screens send back to complete it.
    public sealed record Placed(long Version) : PlaceOrderResult;

    public sealed record AlreadyPlaced : PlaceOrderResult;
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
            return new PlaceOrderResult.Placed(await _repository.Save(order));
        }
        catch (AggregateConflictException)
        {
            // A new BaristaOrder always appends with NoStream, so a conflict means this order id is already stored.
            logger.LogInformation("Order {OrderId} was already placed; ignoring the duplicate.", command.Id);
            return new PlaceOrderResult.AlreadyPlaced();
        }
    }
}
