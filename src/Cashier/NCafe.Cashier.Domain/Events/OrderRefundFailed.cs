using NCafe.Core.Domain;

namespace NCafe.Cashier.Domain.Events;

internal sealed record OrderRefundFailed : Event
{
    public OrderRefundFailed(Guid id, int attempt, decimal amount, string reason, DateTimeOffset failedAt)
    {
        Id = id;
        Attempt = attempt;
        Amount = amount;
        Reason = reason;
        FailedAt = failedAt;
    }

    public int Attempt { get; }
    public decimal Amount { get; }
    public string Reason { get; }
    public DateTimeOffset FailedAt { get; }
}
