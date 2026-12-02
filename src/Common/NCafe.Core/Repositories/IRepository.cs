using NCafe.Core.Domain;

namespace NCafe.Core.Repositories;

public interface IRepository
{
    /// <returns>The aggregate, or null when its stream does not exist.</returns>
    Task<TAggregate> GetById<TAggregate>(Guid id)
        where TAggregate : AggregateRoot;

    /// <returns>The aggregate, or null when its stream does not exist.</returns>
    /// <exception cref="Exceptions.AggregateConflictException">The stream exists at another revision than expectedVersion.</exception>
    Task<TAggregate> GetById<TAggregate>(Guid id, long expectedVersion)
        where TAggregate : AggregateRoot;

    /// <returns>The stream revision after the append, as the store reports it.</returns>
    Task<long> Save(AggregateRoot aggregate);
}
