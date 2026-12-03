using NCafe.Core.Domain;

namespace NCafe.Cashier.Domain.Events;

internal sealed record OrderPaymentDeclined : Event
{
    public OrderPaymentDeclined(Guid id, int attempt, decimal amount, string reason, DateTimeOffset declinedAt)
    {
        Id = id;
        Attempt = attempt;
        Amount = amount;
        Reason = reason;
        DeclinedAt = declinedAt;
    }

    public int Attempt { get; }
    public decimal Amount { get; }
    public string Reason { get; }
    public DateTimeOffset DeclinedAt { get; }
}
