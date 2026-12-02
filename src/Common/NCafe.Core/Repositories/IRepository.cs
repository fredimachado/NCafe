using NCafe.Core.Domain;

namespace NCafe.Core.Repositories;

public interface IRepository
{
    /// <returns>The aggregate, or null when its stream does not exist.</returns>
    Task<TAggregate> GetById<TAggregate>(Guid id)
        where TAggregate : AggregateRoot;

    Task Save(AggregateRoot aggregate);
}
