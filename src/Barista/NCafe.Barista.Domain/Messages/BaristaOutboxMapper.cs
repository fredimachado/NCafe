using NCafe.Barista.Domain.Events;
using NCafe.Core.Domain;
using NCafe.Core.MessageBus;

namespace NCafe.Barista.Domain.Messages;

public sealed class BaristaOutboxMapper : IOutboxMessageMapper
{
    public OutboxMapping Map(Event @event) => @event switch
    {
        OrderPreparationStarted started => new OutboxMapping.Publish(
            new OrderPreparationStartedMessage(started.Id, started.PreparationStartedAt, started.Remake)),
        OrderPrepared prepared => new OutboxMapping.Publish(
            new OrderPreparedMessage(prepared.Id, prepared.OrderPreparedAt, prepared.Remake)),
        // OrderPlaced and OrderRemakeRequested are Cashier's facts received from the bus; Barista never republishes them.
        _ => new OutboxMapping.Ignore(),
    };
}
