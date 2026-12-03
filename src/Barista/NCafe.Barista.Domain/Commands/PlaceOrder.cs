using MediatR;
using Microsoft.Extensions.Logging;
using NCafe.Barista.Domain.Entities;
using NCafe.Barista.Domain.Exceptions;
using NCafe.Barista.Domain.ValueObjects;
using NCafe.Core.Exceptions;
using NCafe.Core.Repositories;

namespace NCafe.Barista.Domain.Commands;

public record PlaceOrder(Guid Id, OrderItem[] OrderItems, string Customer) : IRequest<PlaceOrderResult>;
public record OrderItem(Guid ProductId, string Name, int Quantity, decimal Price);

// Closed: only this assembly can derive from it, and both cases are sealed, so these two are all there is.
public closed record PlaceOrderResult
{
    // A redelivery can retry a failed hub send with the current state of an open ticket.
    public sealed record Placed(Ticket Ticket) : PlaceOrderResult;

    public sealed record Ignored : PlaceOrderResult;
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
            return new PlaceOrderResult.Placed(order.ToTicket(await _repository.Save(order)));
        }
        catch (AggregateConflictException)
        {
            // A new order appends with NoStream. A conflict means placement or cancel already started the stream.
            logger.LogInformation("Order {OrderId} was already stored before this delivery; announcing it again if still open.", command.Id);
            var stored = await _repository.GetLatest<BaristaOrder>(command.Id) ?? throw new OrderNotFoundException(command.Id);
            return stored.IsOpen
                ? new PlaceOrderResult.Placed(stored.ToTicket(stored.Version))
                : new PlaceOrderResult.Ignored();
        }
    }
}
