using NCafe.Core.Domain;
using NCafe.Core.Exceptions;
using NCafe.Core.Repositories;
using System.Collections.Generic;

namespace NCafe.Barista.Domain.Tests;

// Models messages handled one after another. Concurrent loads use fakes that throw on conflicting saves.
internal sealed class InMemoryRepository : IRepository
{
    private readonly Dictionary<Guid, AggregateRoot> _aggregates = [];

    public Task<TAggregate> GetLatest<TAggregate>(Guid id) where TAggregate : AggregateRoot =>
        Task.FromResult((TAggregate)_aggregates.GetValueOrDefault(id));

    public async Task<TAggregate> GetById<TAggregate>(Guid id, long expectedVersion) where TAggregate : AggregateRoot
    {
        var aggregate = await GetLatest<TAggregate>(id);
        if (aggregate?.GetPendingEvents().Last().Version != expectedVersion)
        {
            throw new AggregateConflictException(typeof(TAggregate), id);
        }

        return aggregate;
    }

    public Task<long> Save(AggregateRoot aggregate)
    {
        if (_aggregates.TryGetValue(aggregate.Id, out var stored) && !ReferenceEquals(aggregate, stored))
        {
            throw new AggregateConflictException(aggregate.GetType(), aggregate.Id);
        }

        _aggregates[aggregate.Id] = aggregate;
        return Task.FromResult(aggregate.GetPendingEvents().Last().Version);
    }
}
