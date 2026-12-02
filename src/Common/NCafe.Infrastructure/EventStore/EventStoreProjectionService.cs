using KurrentDB.Client;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NCafe.Core.Domain;
using NCafe.Core.Projections;
using NCafe.Core.ReadModels;
using NCafe.Infrastructure.ReadModels;
using System.Diagnostics;
using System.Text.Json;

namespace NCafe.Infrastructure.EventStore;

internal sealed class EventStoreProjectionService<T>(
    KurrentDBClient client,
    RedisProjectionStore<T> store,
    IOptions<ProjectionResubscribeSettings> resubscribe,
    ILogger<EventStoreProjectionService<T>> logger) : IProjectionService<T> where T : ReadModel
{
    private readonly KurrentDBClient _client = client;
    private readonly RedisProjectionStore<T> _store = store;
    private readonly ProjectionResubscribeSettings _settings = resubscribe.Value;
    private readonly ILogger _logger = logger;

    private readonly Dictionary<string, Handler> _handlersMap = [];

    // Closed: a handler either builds a new model or changes the stored one. Nested types are internal, never public
    // or private: InfrastructureTests requires BeInternal() of nested types too.
    internal abstract record Handler
    {
        private Handler() { }

        internal sealed record Create(Func<ResolvedEvent, T> Build) : Handler;

        internal sealed record Update(Func<ResolvedEvent, Guid> GetId, Action<ResolvedEvent, T> Apply) : Handler;
    }

    public async Task Run(CancellationToken cancellationToken)
    {
        var streamName = $"$ce-{JsonNamingPolicy.CamelCase.ConvertName(typeof(T).Name)}";
        var failures = 0;
        while (true)
        {
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                // The subscription's known checkpoint: what it believes the store holds.
                var known = await _store.GetCheckpoint();
                // The read takes no token, so shutdown may have started while it ran: do not subscribe then.
                cancellationToken.ThrowIfCancellationRequested();
                _logger.LogInformation("Subscribing to EventStore stream '{EventStoreStream}' after checkpoint {Checkpoint}.",
                    streamName, known);
                var start = known is { } checkpoint ? FromStream.After(new StreamPosition(checkpoint)) : FromStream.Start;
                await using var subscription = _client.SubscribeToStream(streamName, start, resolveLinkTos: true,
                    cancellationToken: cancellationToken);
                await foreach (var message in subscription.Messages)
                {
                    switch (message)
                    {
                        case StreamMessage.Event { ResolvedEvent: var resolvedEvent }:
                            known = await Project(streamName, resolvedEvent, known, cancellationToken);
                            failures = 0;
                            break;
                        case StreamMessage.CaughtUp:
                            failures = 0;
                            _logger.LogInformation("Caught up with EventStore stream '{EventStoreStream}'.", streamName);
                            break;
                    }
                }

                // The server ended the subscription without an error: resubscribe like after any other drop.
            }
            catch (Exception) when (cancellationToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                failures++;
                _logger.LogError(ex, "Projection of EventStore stream '{EventStoreStream}' failed; resubscribing from the last checkpoint in {Delay}.",
                    streamName, _settings.DelayBefore(failures));
            }

            try
            {
                await Task.Delay(_settings.DelayBefore(Math.Max(failures, 1)), cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return;
            }
        }
    }

    // Returns the new known checkpoint. Commits only on top of the known checkpoint, never on a freshly read one:
    // a store that went backwards must cause a resubscribe, not a commit that forks the read side.
    // Invariant: an event changes the read side at most once per key prefix, and the checkpoint never moves
    // backwards, even with several instances of the service sharing the store.
    private async Task<ulong?> Project(string streamName, ResolvedEvent resolvedEvent, ulong? known, CancellationToken cancellationToken)
    {
        var eventType = resolvedEvent.Event.EventType;
        var position = resolvedEvent.OriginalEventNumber.ToUInt64();
        _logger.LogDebug("Received {EventType} at position {Position} of '{EventStoreStream}'.",
            eventType, position, streamName);
        if (known >= position)
        {
            // Only an adopted checkpoint (another instance's progress) is ahead of a delivered event. The store may have
            // moved since it was adopted, so skip only what the stored checkpoint still includes.
            var stored = await _store.GetCheckpoint();
            var current = stored == known ? known : ReadSideMoved(streamName, stored, known, position);
            _logger.LogDebug("Skipping {EventType} at position {Position}: checkpoint {Checkpoint} already includes it.",
                eventType, position, current);
            return current;
        }

        if (!_handlersMap.TryGetValue(eventType, out var handler))
        {
            _logger.LogInformation("Skipping event '{EventType}' because it is not mapped.", eventType);
            return known;
        }

        cancellationToken.ThrowIfCancellationRequested();
        T model;
        switch (handler)
        {
            case Handler.Create(var build):
                model = build(resolvedEvent);
                break;
            case Handler.Update(var getId, var apply):
                var id = getId(resolvedEvent);
                // One HMGET: the model and the checkpoint it was stored at. Only a model read at the known
                // checkpoint may be changed; any other read means the read side moved.
                var (current, readCheckpoint) = await _store.ReadForUpdate(id);
                if (readCheckpoint != known)
                {
                    return ReadSideMoved(streamName, readCheckpoint, known, position);
                }

                model = current ?? throw new InvalidOperationException(
                    $"{typeof(T).Name} {id} does not exist, so {eventType} cannot update it.");
                apply(resolvedEvent, model);
                break;
            default:
                throw new UnreachableException();
        }

        // Event is the event in the aggregate's own stream; OriginalEventNumber is the link's position in the category.
        if (model is AggregateReadModel aggregateModel)
        {
            aggregateModel.Version = resolvedEvent.Event.EventNumber.ToInt64();
        }

        // Redis errors and timeouts throw to Run, which resolves them by resubscribing from the stored checkpoint.
        switch (await _store.TryCommit(model, position, known))
        {
            case CommitResult.Committed:
                _logger.LogDebug("Committed {EventType} for read model {ReadModelId} at position {Position}.",
                    eventType, model.Id, position);
                return position;
            case CommitResult.Conflict(var stored):
                return ReadSideMoved(streamName, stored, known, position);
            default:
                throw new UnreachableException();
        }
    }

    // The store holds another checkpoint than this subscription's known one. At or past the event: the event is
    // already applied (another instance, or an earlier commit of this one whose reply was lost), so skip it and
    // adopt the stored checkpoint. Otherwise the read side went backwards: throw, so Run resubscribes from it.
    private static ulong? ReadSideMoved(string streamName, ulong? stored, ulong? known, ulong position) =>
        stored >= position
            ? stored
            : throw new InvalidOperationException(
                $"Checkpoint of '{streamName}' is {stored?.ToString() ?? "absent"}, but this subscription expected {known?.ToString() ?? "none"}. The read side changed under it; resubscribing from the stored checkpoint.");

    public void OnCreate<TEvent>(Func<TEvent, T> handler) where TEvent : Event
    {
        MapEventHandler<TEvent>(new Handler.Create(resolvedEvent => handler(GetEvent<TEvent>(resolvedEvent))));
    }

    public void OnUpdate<TEvent>(GetModelId<TEvent> getId, ModelUpdate<TEvent, T> update) where TEvent : Event
    {
        MapEventHandler<TEvent>(new Handler.Update(
            resolvedEvent => getId(GetEvent<TEvent>(resolvedEvent)),
            (resolvedEvent, model) => update(GetEvent<TEvent>(resolvedEvent), model)));
    }

    private void MapEventHandler<TEvent>(Handler handler) where TEvent : class, IEvent
    {
        if (!_handlersMap.TryAdd(typeof(TEvent).Name, handler))
        {
            throw new ArgumentException($"Event type {typeof(TEvent).Name} already has a handler.");
        }
    }

    private static TEvent GetEvent<TEvent>(ResolvedEvent resolvedEvent)
    {
        return (TEvent)JsonSerializer.Deserialize(resolvedEvent.Event.Data.Span, typeof(TEvent));
    }
}
