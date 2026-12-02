namespace NCafe.Core.ReadModels;

// A read model of one aggregate: Id is the aggregate id, Version the stream revision of the last event applied to it.
// EventStoreProjectionService sets Version; projection handlers never do.
public abstract class AggregateReadModel : ReadModel
{
    public long Version { get; set; }
}
