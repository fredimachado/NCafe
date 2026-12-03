using NCafe.Barista.Domain.ValueObjects;
using NCafe.Shared.Hubs;
using OrderItem = NCafe.Shared.Hubs.OrderItem;

namespace NCafe.Barista.Api.Hubs;

internal static class HubOrders
{
    public static Order ToHubOrder(this Ticket ticket) =>
        new(ticket.Id, ticket.Items.Select(item => new OrderItem(item.Name, item.Quantity)).ToArray(), ticket.Customer,
            ticket.OrderPlacedAt, ticket.Version, ticket.Remake, ticket.PreparationStartedAt);
}
