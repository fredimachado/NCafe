using NCafe.Cashier.Domain.Events;
using NCafe.Core.Domain;
using NCafe.Core.MessageBus;

namespace NCafe.Cashier.Domain.Messages;

public sealed class CashierOutboxMapper : IOutboxMessageMapper
{
    public OutboxMapping Map(Event @event) => @event switch
    {
        // Order.PlaceOrder rejects an empty order, so null Items can only mean a legacy event.
        OrderPlaced { Items: null } => new OutboxMapping.Skip(
            "OrderPlaced was stored before it carried its items; skipped."),
        OrderPlaced placed => new OutboxMapping.Publish(new OrderPlacedMessage(
            placed.Id,
            placed.Items.Select(i => new OrderItem(i.ProductId, i.Name, i.Quantity, i.Price)).ToArray(),
            placed.Customer.Name)),
        OrderCanceled canceled => new OutboxMapping.Publish(new OrderCanceledMessage(canceled.Id, canceled.CanceledAt)),
        OrderRemakeRequested remake => new OutboxMapping.Publish(
            new OrderRemakeRequestedMessage(remake.Id, remake.Remake, remake.RequestedAt)),
        _ => new OutboxMapping.Ignore(),
    };
}
