using KurrentDB.Client;
using Microsoft.Extensions.Logging;
using NCafe.Core.Domain;
using NCafe.Core.Exceptions;
using NCafe.Core.Repositories;

namespace NCafe.Infrastructure.EventStore;

internal class EventStoreRepository(KurrentDBClient KurrentDBClient, ILogger<EventStoreRepository> logger) : IRepository
{
    private readonly KurrentDBClient _eventStoreClient = KurrentDBClient;
    private readonly ILogger _logger = logger;

    private async Task<TAggregate> Load<TAggregate>(Guid id) where TAggregate : AggregateRoot
    {
        _logger.LogInformation("Loading aggregate {AggregateType} with ID {AggregateId}", typeof(TAggregate).Name, id);

        var streamName = ToStreamName(id, typeof(TAggregate));

        var result = _eventStoreClient.ReadStreamAsync(
            Direction.Forwards,
            streamName,
            StreamPosition.Start);

        // Enumerating a missing stream throws StreamNotFoundException.
        if (await result.ReadState == ReadState.StreamNotFound)
        {
            _logger.LogInformation("Aggregate {AggregateType} with ID {AggregateId} does not exist", typeof(TAggregate).Name, id);
            return null;
        }

        var aggregate = (TAggregate)Activator.CreateInstance(typeof(TAggregate), nonPublic: true);
        var events = await result.ToListAsync();
        _logger.LogTrace("Applying {EventCount} events for aggregate {AggregateType} with ID {AggregateId}",
            events.Count, typeof(TAggregate).Name, id);

        foreach (var @event in events)
        {
            var state = @event.AsAggregateEvent();

            aggregate.ApplyEvent(state);

            _logger.LogTrace("Applied event {EventType} to aggregate {AggregateType} with ID {AggregateId}. Event: {@Event}",
                state.GetType().Name, typeof(TAggregate).Name, id, state);
        }

        return aggregate;
    }

    // Compared at load, so a stale screen is rejected before any domain rule runs. Save's append-time check rejects a
    // write that raced in between.
    public async Task<TAggregate> GetById<TAggregate>(Guid id, long expectedVersion) where TAggregate : AggregateRoot
    {
        var aggregate = await Load<TAggregate>(id);
        if (aggregate is not null && aggregate.Version != expectedVersion)
        {
            _logger.LogInformation("Aggregate {AggregateType} with ID {AggregateId} is at version {Version}, not {ExpectedVersion}",
                typeof(TAggregate).Name, id, aggregate.Version, expectedVersion);
            throw new AggregateConflictException(typeof(TAggregate), id);
        }

        return aggregate;
    }

    public Task<TAggregate> GetLatest<TAggregate>(Guid id) where TAggregate : AggregateRoot => Load<TAggregate>(id);

    public async Task<long> Save(AggregateRoot aggregate)
    {
        _logger.LogInformation("Saving aggregate {AggregateType} with ID {AggregateId}", aggregate.GetType().Name, aggregate.Id);

        var streamName = ToStreamName(aggregate.Id, aggregate.GetType());
        var pendingEvents = aggregate.GetPendingEvents().ToArray();

        var expectedVersion = aggregate.Version - pendingEvents.Length;

        var eventsToAppend = pendingEvents
            .Select(e => e.AsEventData())
            .ToArray();

        _logger.LogTrace("Appending {EventCount} events to aggregate {AggregateType} with ID {AggregateId}. Events: {@Events}.",
            eventsToAppend.Length, aggregate.GetType().Name, aggregate.Id, pendingEvents);

        var expectedState = expectedVersion < 0 ? StreamState.NoStream : StreamState.StreamRevision((ulong)expectedVersion);
        IWriteResult result;
        try
        {
            result = await _eventStoreClient.AppendToStreamAsync(streamName, expectedState, eventsToAppend);
        }
        catch (WrongExpectedVersionException ex)
        {
            throw new AggregateConflictException(aggregate.GetType(), aggregate.Id, ex);
        }

        var version = result.NextExpectedStreamState.ToInt64();
        _logger.LogInformation("Saved aggregate {AggregateType} with ID {AggregateId}. Version: {Version}",
            aggregate.GetType().Name, aggregate.Id, version);

        aggregate.ClearPendingEvents();
        return version;
    }

    private static string ToStreamName(Guid id, Type type)
    {
        return $"{char.ToLower(type.Name[0])}{type.Name.AsSpan()[1..]}-{id:N}";
    }
}
