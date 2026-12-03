namespace NCafe.Core.ReadModels;

// A read model of one aggregate: Id is the aggregate id, Version the stream revision of the last event applied to it.
// A projection's Version is set by EventStoreProjectionService (projection handlers never set it); a model kept by
// IReadModelWriter takes it from the producer's message.
public abstract class AggregateReadModel : ReadModel
{
    public long Version { get; set; }
}
