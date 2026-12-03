using NCafe.Core.MessageBus;
using System.Text.Json.Serialization;

namespace NCafe.Cashier.Domain.Messages;

// Cashier's own copy of Barista's contract (contracts/pacts/Cashier-Barista.json). JsonRequired: a body without Remake
// would bind 0 and be applied to the first preparation; it fails deserialization and is dead-lettered instead.
[Message("barista")]
public sealed record OrderPreparationStartedMessage(Guid Id, DateTimeOffset StartedAt, [property: JsonRequired] int Remake) : IBusMessage;
