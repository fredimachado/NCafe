using NCafe.Core.Domain;

namespace NCafe.Core.MessageBus;

public interface IOutboxMessageMapper
{
    // Pure: no I/O. Throwing means the event can never be mapped; the relay parks it.
    OutboxMapping Map(Event @event);
}

public abstract record OutboxMapping
{
    private OutboxMapping()
    {
    }

    // The relay publishes the message and acknowledges the event after the broker confirms it.
    public sealed record Publish(IBusMessage Message) : OutboxMapping;

    // An integration event that must not be published; the relay logs the reason at Information and acknowledges it.
    public sealed record Skip(string Reason) : OutboxMapping;

    // Not an integration event; the relay acknowledges it.
    public sealed record Ignore : OutboxMapping;
}
