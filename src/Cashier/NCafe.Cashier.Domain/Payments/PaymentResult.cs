namespace NCafe.Cashier.Domain.Payments;

public abstract record PaymentResult
{
    private PaymentResult()
    {
    }

    public sealed record Approved(string Reference) : PaymentResult;
    public sealed record Declined(string Reason) : PaymentResult;
}
