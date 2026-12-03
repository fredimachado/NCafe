namespace NCafe.Shared.Hubs;

// Screens hide any copy at or below the revision that completed the order.
public sealed record CompletedOrder(Guid Id, long Version);
