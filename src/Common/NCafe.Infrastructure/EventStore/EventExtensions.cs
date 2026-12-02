using KurrentDB.Client;
using NCafe.Core.Domain;
using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace NCafe.Infrastructure.EventStore;

internal static class EventExtensions
{
    private const string EventClrTypeNameHeader = "EventClrTypeName";
    private const string TraceIdHeader = "$traceId";
    private const string SpanIdHeader = "$spanId";

    public static Event AsAggregateEvent(this ResolvedEvent resolvedEvent)
    {
        var eventClrTypeName = JsonDocument.Parse(resolvedEvent.Event.Metadata)
            .RootElement
            .GetProperty(EventClrTypeNameHeader)
            .GetString();

        if (JsonSerializer.Deserialize(resolvedEvent.Event.Data.Span, Type.GetType(eventClrTypeName)) is Event @event)
        {
            return @event;
        }

        throw new ApplicationException($"Could not deserialise {eventClrTypeName} as an Event (metadata: {Encoding.UTF8.GetString(resolvedEvent.Event.Data.ToArray())}");
    }

    /// <summary>
    /// Reads the trace KurrentDB.Client wrote into the event metadata on append, so work done later
    /// for this event continues the trace of the request that stored it.
    /// </summary>
    /// <returns>The remote parent context, or <c>default</c> when the metadata carries no valid trace.</returns>
    public static ActivityContext ReadTraceParent(ReadOnlySpan<byte> metadata)
    {
        try
        {
            using var document = JsonDocument.Parse(metadata.ToArray());
            var root = document.RootElement;
            // A root that is not an object makes TryGetProperty throw InvalidOperationException, caught below.
            if (!root.TryGetProperty(TraceIdHeader, out var traceIdElement) || traceIdElement.ValueKind != JsonValueKind.String
                || !root.TryGetProperty(SpanIdHeader, out var spanIdElement) || spanIdElement.ValueKind != JsonValueKind.String)
            {
                return default;
            }

            var traceId = traceIdElement.GetString()!;
            var spanId = spanIdElement.GetString()!;
            if (!IsLowercaseHexId(traceId, 32) || !IsLowercaseHexId(spanId, 16))
            {
                return default;
            }

            return new ActivityContext(
                ActivityTraceId.CreateFromString(traceId),
                ActivitySpanId.CreateFromString(spanId),
                ActivityTraceFlags.Recorded,
                isRemote: true);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            // Malformed metadata loses the trace link, not the event.
            return default;
        }
    }

    // W3C trace context: lowercase hex of a fixed length, and an all-zero id is invalid.
    private static bool IsLowercaseHexId(string value, int length) =>
        value.Length == length
        && value.All(c => char.IsAsciiDigit(c) || c is >= 'a' and <= 'f')
        && value.Any(c => c != '0');

    public static EventData AsEventData(this IEvent @event)
    {
        return new EventData(Uuid.NewUuid(), @event.GetType().Name, Serialize(@event), SerializeEventMetadata(@event));
    }

    private static byte[] SerializeEventMetadata(IEvent @event)
    {
        var metadata = new Dictionary<string, string>
        {
            { EventClrTypeNameHeader, @event.GetType().AssemblyQualifiedName }
        };

        return Serialize(metadata);
    }

    private static byte[] Serialize(object value)
    {
        return JsonSerializer.SerializeToUtf8Bytes(value, value.GetType());
    }
}
