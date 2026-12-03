using NCafe.Admin.Domain.Events;
using NCafe.Core.Domain;
using NCafe.Core.MessageBus;

namespace NCafe.Admin.Domain.Messages;

public sealed class AdminOutboxMapper : IOutboxMessageMapper
{
    public OutboxMapping Map(Event @event) => @event switch
    {
        ProductCreated created => new OutboxMapping.Publish(
            new ProductCreatedMessage(created.Id, created.Name, created.Description, created.Price, created.Version)),
        ProductChanged changed => new OutboxMapping.Publish(
            new ProductChangedMessage(changed.Id, changed.Name, changed.Description, changed.Price, changed.Version)),
        ProductDeleted deleted => new OutboxMapping.Publish(new ProductDeletedMessage(deleted.Id, deleted.Version)),
        _ => new OutboxMapping.Ignore(),
    };
}
