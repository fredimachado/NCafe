using NCafe.Core.MessageBus;
using System.Text.Json.Serialization;

namespace NCafe.Barista.Domain.Messages;

// Barista's copy of Cashier's contract (contracts/pacts/Barista-Cashier.json). JsonRequired: a body without OrderItems
// fails deserialization and is dead-lettered before the handler runs.
[Message("cashier")]
public sealed record OrderPlacedMessage(Guid Id, [property: JsonRequired] OrderItem[] OrderItems, string CustomerName) : IBusMessage;

public sealed record OrderItem(Guid ProductId, string Name, int Quantity, decimal Price);
