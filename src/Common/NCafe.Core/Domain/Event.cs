using System.Text.Json.Serialization;

namespace NCafe.Core.Domain;

public abstract record Event : IEvent
{
    public Guid Id { get; init; }

    [JsonInclude]
    long IEvent.Version { get; set; }

    // The event's revision in its aggregate's stream (the first event is 0). It equals the stored event number: the
    // repository appends at the revision RaiseEvent numbered from. JsonIgnore: IEvent.Version is what is stored.
    [JsonIgnore]
    public long Version => ((IEvent)this).Version;
}
