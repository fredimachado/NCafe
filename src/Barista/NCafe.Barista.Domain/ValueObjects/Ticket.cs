namespace NCafe.Barista.Domain.ValueObjects;

// An open ticket with the stream revision screens send back to start or complete it.
public sealed record Ticket(
    Guid Id,
    long Version,
    int Remake,
    string Customer,
    IReadOnlyCollection<OrderItem> Items,
    DateTimeOffset OrderPlacedAt,
    DateTimeOffset? PreparationStartedAt);
