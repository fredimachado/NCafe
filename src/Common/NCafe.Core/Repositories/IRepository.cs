using NCafe.Core.Domain;

namespace NCafe.Core.Repositories;

public interface IRepository
{
    /// <returns>The aggregate, or null when its stream does not exist.</returns>
    /// <exception cref="Exceptions.AggregateConflictException">The stream exists at another revision than expectedVersion.</exception>
    Task<TAggregate> GetById<TAggregate>(Guid id, long expectedVersion)
        where TAggregate : AggregateRoot;

    /// <summary>Loads the aggregate at its current revision. Only for writes no screen made (integration messages);
    /// a screen's command uses GetById with the version it saw. Save still rejects an append that raced in.</summary>
    /// <returns>The aggregate, or null when its stream does not exist.</returns>
    Task<TAggregate> GetLatest<TAggregate>(Guid id)
        where TAggregate : AggregateRoot;

    /// <returns>The stream revision after the append, as the store reports it.</returns>
    Task<long> Save(AggregateRoot aggregate);
}
