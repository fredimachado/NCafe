using Grpc.Core;
using KurrentDB.Client;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NCafe.Core.Domain;
using NCafe.Core.MessageBus;
using NCafe.Infrastructure.MessageBrokers.RabbitMQ;
using System.Diagnostics;
using System.Text;

namespace NCafe.Infrastructure.EventStore;

// Reads the service's own event streams through a persistent subscription and publishes the integration messages
// its mapper produces. The event store is the outbox: an event is acknowledged only after the broker confirmed
// its message, so delivery is at least once.
internal sealed class EventStoreOutboxRelay(
    KurrentDBPersistentSubscriptionsClient subscriptions,
    IOutboxMessageMapper mapper,
    RabbitMqPublisher publisher,
    IOptions<OutboxRelaySettings> options,
    ILogger<EventStoreOutboxRelay> logger) : BackgroundService
{
    internal const string ActivitySourceName = "NCafe.MessageBus.OutboxRelay";

    // Static and never disposed: it lives as long as the process, like RabbitMqConsumerService's source.
    private static readonly ActivitySource RelayActivitySource = new(ActivitySourceName);

    private readonly KurrentDBPersistentSubscriptionsClient _subscriptions = subscriptions;
    private readonly IOutboxMessageMapper _mapper = mapper;
    private readonly RabbitMqPublisher _publisher = publisher;
    private readonly OutboxRelaySettings _settings = options.Value;
    private readonly ILogger _logger = logger;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var failures = 0;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                // Null when the stored group cannot be used safely; the backoff below retries until it is fixed.
                if (await EnsureGroupAsync(stoppingToken) is int maxRetryCount)
                {
                    // bufferSize 1: one event in flight, so a held event never ages other events past MessageTimeout.
                    await using var subscription = _subscriptions.SubscribeToStream(_settings.Stream, _settings.GroupName,
                        bufferSize: 1, cancellationToken: stoppingToken);
                    await foreach (var message in subscription.Messages.WithCancellation(stoppingToken))
                    {
                        if (message is PersistentSubscriptionMessage.SubscriptionConfirmation)
                        {
                            failures = 0;
                            _logger.LogInformation("Outbox relay subscribed to {Stream} as {GroupName}.",
                                _settings.Stream, _settings.GroupName);
                        }
                        else if (message is PersistentSubscriptionMessage.Event(var resolved, var retryCount))
                        {
                            await RelayAsync(subscription, resolved, retryCount ?? 0, maxRetryCount, stoppingToken);
                        }
                        else if (message is PersistentSubscriptionMessage.NotFound)
                        {
                            _logger.LogWarning("Outbox relay group {GroupName} on {Stream} was not found; recreating it.",
                                _settings.GroupName, _settings.Stream);
                            break;
                        }
                    }
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Outbox relay subscription to {Stream} ended; resubscribing in {Delay}.",
                    _settings.Stream, _settings.RetryDelay(failures));
            }

            // Every end of the subscription comes here, so the loop never spins.
            try
            {
                await Task.Delay(_settings.RetryDelay(failures++), stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
        }
    }

    // Returns the group's stored maxRetryCount: KurrentDB enforces that value, whatever this relay is configured with.
    // Returns null when the stored settings are missing, ResolveLinkTos is off, or the stored messageTimeout is too short.
    private async Task<int?> EnsureGroupAsync(CancellationToken cancellationToken)
    {
        try
        {
            await _subscriptions.CreateToStreamAsync(_settings.Stream, _settings.GroupName,
                new PersistentSubscriptionSettings(resolveLinkTos: true, startFrom: StreamPosition.Start,
                    messageTimeout: OutboxRelaySettings.MessageTimeout, maxRetryCount: _settings.MaxRetryCount,
                    consumerStrategyName: SystemConsumerStrategies.DispatchToSingle),
                cancellationToken: cancellationToken);
        }
        catch (RpcException ex) when (ex.StatusCode == StatusCode.AlreadyExists)
        {
            // Group settings apply only on creation; an existing group is never updated.
        }

        var info = await _subscriptions.GetInfoToStreamAsync(_settings.Stream, _settings.GroupName,
            cancellationToken: cancellationToken);
        var settings = info.Settings;
        if (settings is null)
        {
            // Without the stored settings the timeout cannot be checked, so the relay does not consume the group.
            _logger.LogError("Group {GroupName} on {Stream} reported no settings, so the relay cannot check its message timeout "
                + "or retry limit; it does not consume the group and asks again after a backoff.",
                _settings.GroupName, _settings.Stream);
            return null;
        }

        // Without ResolveLinkTos the group delivers raw $> link events; the system-event ack would drop them silently.
        if (!settings.ResolveLinkTos)
        {
            _logger.LogError("Group {GroupName} on {Stream} has ResolveLinkTos {Stored}, but the relay needs it enabled so "
                + "category links resolve to their events. The relay does not consume the group until ResolveLinkTos is "
                + "enabled; update the existing group in place rather than deleting it. See https://fredimachado.github.io/NCafe/operations/parked-events#update-the-group-in-place",
                _settings.GroupName, _settings.Stream, settings.ResolveLinkTos);
            return null;
        }

        // KurrentDB enforces the stored messageTimeout too. Shorter than one delivery's budget, it would redeliver an
        // event the relay still holds and park the last delivery before the relay could.
        var required = OutboxRelaySettings.PublishTimeout + _settings.MaxRetryDelay + OutboxRelaySettings.SettlementMargin;
        if (settings.MessageTimeout < required)
        {
            _logger.LogError("Group {GroupName} on {Stream} has MessageTimeout {Stored}, but the relay needs at least {Required} "
                + "(publish timeout, EventStore:OutboxRelay:MaxRetryDelay and settlement margin). The relay does not consume "
                + "the group until its message timeout is raised to at least that value; update the existing group in place "
                + "rather than deleting it. See https://fredimachado.github.io/NCafe/operations/parked-events#update-the-group-in-place",
                _settings.GroupName, _settings.Stream, settings.MessageTimeout, required);
            return null;
        }

        var stored = settings.MaxRetryCount;
        if (stored != _settings.MaxRetryCount)
        {
            _logger.LogWarning("Group {GroupName} on {Stream} has MaxRetryCount {Stored}, but EventStore:OutboxRelay:MaxRetryCount is "
                + "{Configured}. Group settings apply only when the group is created; the relay uses the stored value. "
                + "See https://fredimachado.github.io/NCafe/operations/parked-events#update-the-group-in-place",
                _settings.GroupName, _settings.Stream, stored, _settings.MaxRetryCount);
        }

        return stored;
    }

    private async Task RelayAsync(KurrentDBPersistentSubscriptionsClient.PersistentSubscriptionResult subscription,
        ResolvedEvent resolved, int retryCount, int maxRetryCount, CancellationToken stoppingToken)
    {
        // A link whose target stream was deleted arrives without its event. Nothing can be published for it, and
        // leaving it would block the group, so it is parked; its data names the missing target ("number@stream").
        if (resolved.Event is null)
        {
            var link = resolved.Link;
            _logger.LogError("Parking link {LinkEventId} at {LinkStream}/{LinkNumber}: its target {Target} no longer exists.",
                link.EventId.ToGuid(), link.EventStreamId, link.EventNumber.ToInt64(), Encoding.UTF8.GetString(link.Data.Span));
            await subscription.Nack(PersistentSubscriptionNakEventAction.Park, "Unresolved link", resolved);
            return;
        }

        var eventType = resolved.Event.EventType;
        // The resolved event's id, not the link's, so the message id stays stable whatever links to the event.
        var eventId = resolved.Event.EventId.ToGuid();

        // KurrentDB's own events ($metadata when a stream is deleted) are linked into the category too.
        // They are never integration events.
        if (eventType.StartsWith('$'))
        {
            _logger.LogDebug("Acknowledged {EventType} {EventId}: a system event.", eventType, eventId);
            await subscription.Ack(resolved);
            return;
        }

        Event @event;
        OutboxMapping mapping;
        try
        {
            @event = resolved.AsAggregateEvent();
            mapping = _mapper.Map(@event);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Parking {EventType} {EventId}: it cannot be mapped to an integration message.",
                eventType, eventId);
            await subscription.Nack(PersistentSubscriptionNakEventAction.Park, ex.Message, resolved);
            return;
        }

        switch (mapping)
        {
            case OutboxMapping.Ignore:
                _logger.LogDebug("Acknowledged {EventType} {EventId}: not an integration event.", eventType, eventId);
                await subscription.Ack(resolved);
                return;

            case OutboxMapping.Skip skip:
                _logger.LogInformation("Acknowledged {EventType} {EventId} without publishing: {Reason}",
                    eventType, eventId, skip.Reason);
                await subscription.Ack(resolved);
                return;

            case OutboxMapping.Publish publish:
            {
                // Every NCafe event carries its aggregate id in Id, so the message correlates with its aggregate.
                var identity = new MessageIdentity(eventId, @event.Id);
                // Parent the publish on the trace stored with the event, so one trace runs from the request through Barista.
                using var activity = RelayActivitySource.StartActivity($"{eventType} relay", ActivityKind.Consumer,
                    EventExtensions.ReadTraceParent(resolved.Event.Metadata.Span));
                activity?.SetTag("messaging.message.id", identity.MessageId.ToString());
                activity?.SetTag("messaging.message.conversation_id", identity.CorrelationId.ToString());
                try
                {
                    await _publisher.Publish(publish.Message, identity, OutboxRelaySettings.PublishTimeout, stoppingToken);
                }
                catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
                {
                    // KurrentDB parks on a nack of the last delivery anyway; parking here makes it visible.
                    if (retryCount >= maxRetryCount)
                    {
                        _logger.LogError(ex, "Parking {EventType} {EventId} for {CorrelationId} after {Attempts} failed publish attempts. "
                            + "Replay it as described at https://fredimachado.github.io/NCafe/operations/parked-events",
                            eventType, eventId, identity.CorrelationId, retryCount + 1);
                        await subscription.Nack(PersistentSubscriptionNakEventAction.Park, ex.Message, resolved);
                        return;
                    }

                    var delay = _settings.RetryDelay(retryCount);
                    _logger.LogWarning(ex, "Publishing {EventType} {EventId} failed on delivery {RetryCount}; retrying in {Delay}.",
                        eventType, eventId, retryCount, delay);
                    // KurrentDB redelivers a retried event within milliseconds, so the delay comes before the nack.
                    // A stop cancels the delay and leaves the event unacked for the next subscriber.
                    await Task.Delay(delay, stoppingToken);
                    await subscription.Nack(PersistentSubscriptionNakEventAction.Retry, ex.Message, resolved);
                    return;
                }

                await subscription.Ack(resolved);
                _logger.LogInformation("Relayed {EventType} {EventId} as {MessageType}.",
                    eventType, eventId, publish.Message.GetType().Name);
                return;
            }
        }
    }
}
