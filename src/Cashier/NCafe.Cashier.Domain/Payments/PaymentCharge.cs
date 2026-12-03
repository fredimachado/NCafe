namespace NCafe.Cashier.Domain.Payments;

internal sealed record PaymentCharge(Guid OrderId, int Attempt, decimal Amount)
{
    public string IdempotencyKey => $"{OrderId:N}-{Attempt}";
}
