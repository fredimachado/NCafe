using Ardalis.GuardClauses;
using NCafe.Cashier.Domain.Exceptions;

namespace NCafe.Cashier.Domain.ValueObjects;

// The opaque token a card terminal gives for one payment. Only the gateway reads it.
public sealed record PaymentToken
{
    public const int MaxLength = 100;

    public PaymentToken(string value)
    {
        Guard.Against.NullOrWhiteSpace(value, exceptionCreator: () => new InvalidPaymentTokenException());
        Guard.Against.StringTooLong(value, MaxLength, exceptionCreator: () => new InvalidPaymentTokenException());

        Value = value;
    }

    public string Value { get; }
}
