using NCafe.Core.Domain;

namespace NCafe.Cashier.Domain.Events;

// The charge the screen decided, stored before the gateway is asked, so an answer lost after it is found again.
// PaymentToken is the token's value: a repeat sends the same key and token, for which the gateway answers its first result.
internal sealed record OrderChargeRequested : Event
{
    public OrderChargeRequested(Guid id, int attempt, decimal amount, string paymentToken, DateTimeOffset requestedAt)
    {
        Id = id;
        Attempt = attempt;
        Amount = amount;
        PaymentToken = paymentToken;
        RequestedAt = requestedAt;
    }

    public int Attempt { get; }
    public decimal Amount { get; }
    public string PaymentToken { get; }
    public DateTimeOffset RequestedAt { get; }
}
