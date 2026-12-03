namespace NCafe.Shared.Hubs;

public sealed record Order(Guid Id, OrderItem[] OrderItems, string Customer, DateTimeOffset OrderPlacedAt, long Version, int Remake);

public sealed record OrderItem(string Name, int Quantity);
