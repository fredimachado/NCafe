using NCafe.Barista.Domain.Events;
using NCafe.Core.Domain;
using NCafe.Core.MessageBus;

namespace NCafe.Barista.Domain.Messages;

public sealed class BaristaOutboxMapper : IOutboxMessageMapper
{
    public OutboxMapping Map(Event @event) => @event switch
    {
        OrderPrepared prepared => new OutboxMapping.Publish(new OrderPreparedMessage(prepared.Id, prepared.OrderPreparedAt)),
        // OrderPlaced is Cashier's fact received from the bus; Barista never republishes it.
        _ => new OutboxMapping.Ignore(),
    };
}
