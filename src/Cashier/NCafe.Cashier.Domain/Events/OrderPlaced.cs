using NCafe.Cashier.Domain.ValueObjects;
using NCafe.Core.Domain;

namespace NCafe.Cashier.Domain.Events;

internal sealed record OrderPlaced : Event
{
    public OrderPlaced(Guid id, Customer customer, DateTimeOffset placedAt, IReadOnlyList<OrderPlacedItem> items, decimal total)
    {
        Id = id;
        Customer = customer;
        PlacedAt = placedAt;
        Items = items;
        Total = total;
    }

    public Customer Customer { get; }
    public DateTimeOffset PlacedAt { get; }
    public decimal Total { get; }

    // Null only for events stored before OrderPlaced carried its items: System.Text.Json passes null
    // for a constructor parameter missing from the JSON (EventExtensions.AsAggregateEvent).
    public IReadOnlyList<OrderPlacedItem> Items { get; }
}

internal sealed record OrderPlacedItem(Guid ProductId, string Name, int Quantity, decimal Price);
