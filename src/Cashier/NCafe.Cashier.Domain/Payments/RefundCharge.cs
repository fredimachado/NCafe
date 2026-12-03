namespace NCafe.Cashier.Domain.Payments;

internal sealed record RefundCharge(Guid OrderId, int Attempt, decimal Amount, string ChargeReference)
{
    public string IdempotencyKey => $"{OrderId:N}-refund-{Attempt}";
}
