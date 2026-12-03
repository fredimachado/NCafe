using NCafe.Core.MessageBus;
using System.Text.Json.Serialization;

namespace NCafe.Barista.Domain.Messages;

// Barista's copy of Cashier's contract (contracts/pacts/Barista-Cashier.json). JsonRequired: a body without Remake would
// bind 0, which RemakeOrder refuses only by its guard; it fails deserialization and is dead-lettered instead.
[Message("cashier")]
public sealed record OrderRemakeRequestedMessage(Guid Id, [property: JsonRequired] int Remake, DateTimeOffset RequestedAt) : IBusMessage;
