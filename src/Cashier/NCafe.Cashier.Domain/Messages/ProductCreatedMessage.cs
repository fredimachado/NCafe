using NCafe.Core.MessageBus;
using System.Text.Json.Serialization;

namespace NCafe.Cashier.Domain.Messages;

// Cashier's own copy of Admin's contract (contracts/pacts/Cashier-Admin.json). JsonRequired: a body without Version
// would otherwise bind 0 and be ordered as Admin's first revision; it fails deserialization and is dead-lettered instead.
[Message("admin")]
public sealed record ProductCreatedMessage(
    Guid Id, string Name, string Description, decimal Price, [property: JsonRequired] long Version) : IBusMessage;
