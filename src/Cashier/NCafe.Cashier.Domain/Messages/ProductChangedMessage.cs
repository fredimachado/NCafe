using NCafe.Core.MessageBus;
using System.Text.Json.Serialization;

namespace NCafe.Cashier.Domain.Messages;

// Cashier's own copy of Admin's contract (contracts/pacts/Cashier-Admin.json). JsonRequired: as ProductCreatedMessage.
[Message("admin")]
public sealed record ProductChangedMessage(
    Guid Id, string Name, string Description, decimal Price, [property: JsonRequired] long Version) : IBusMessage;
