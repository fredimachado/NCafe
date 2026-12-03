namespace NCafe.Cashier.Domain.Payments;

public abstract record RefundResult
{
    private RefundResult()
    {
    }

    public sealed record Refunded(string Reference) : RefundResult;
    public sealed record Failed(string Reason) : RefundResult;
}
