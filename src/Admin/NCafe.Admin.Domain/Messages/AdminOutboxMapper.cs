using NCafe.Admin.Domain.Events;
using NCafe.Core.Domain;
using NCafe.Core.MessageBus;

namespace NCafe.Admin.Domain.Messages;

public sealed class AdminOutboxMapper : IOutboxMessageMapper
{
    public OutboxMapping Map(Event @event) => @event switch
    {
        ProductCreated created => new OutboxMapping.Publish(new ProductCreatedMessage(created.Id, created.Name, created.Price)),
        ProductDeleted deleted => new OutboxMapping.Publish(new ProductDeletedMessage(deleted.Id)),
        _ => new OutboxMapping.Ignore(),
    };
}
