using NCafe.Cashier.Domain.ValueObjects;

namespace NCafe.Cashier.Domain.Payments;

// An attempt whose request is stored and whose answer is not: the gateway may have taken the money. It is sent again
// exactly as stored, because the gateway answers its first result only for the same key and token.
internal sealed record RequestedCharge(PaymentCharge Charge, PaymentToken Token)
{
    public PaymentRequest ToRequest() => new(Charge.IdempotencyKey, Charge.Amount, Token);
}
