using NCafe.Core.Domain;

namespace NCafe.Cashier.Domain.Events;

internal sealed record OrderRefunded : Event
{
    public OrderRefunded(Guid id, int attempt, decimal amount, string reference, DateTimeOffset refundedAt)
    {
        Id = id;
        Attempt = attempt;
        Amount = amount;
        Reference = reference;
        RefundedAt = refundedAt;
    }

    public int Attempt { get; }
    public decimal Amount { get; }
    public string Reference { get; }
    public DateTimeOffset RefundedAt { get; }
}
