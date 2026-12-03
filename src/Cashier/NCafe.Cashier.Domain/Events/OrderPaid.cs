using NCafe.Core.Domain;

namespace NCafe.Cashier.Domain.Events;

internal sealed record OrderPaid : Event
{
    public OrderPaid(Guid id, int attempt, decimal amount, string reference, DateTimeOffset paidAt)
    {
        Id = id;
        Attempt = attempt;
        Amount = amount;
        Reference = reference;
        PaidAt = paidAt;
    }

    public int Attempt { get; }
    public decimal Amount { get; }
    public string Reference { get; }
    public DateTimeOffset PaidAt { get; }
}
