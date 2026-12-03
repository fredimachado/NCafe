using NCafe.Cashier.Domain.Payments;

namespace NCafe.Cashier.Api.Payments;

// Stateless: the answer depends only on the request. A charge sent again gets the same answer on any instance and after
// a restart, and a demo user or a test makes a charge fail by choosing the token.
public sealed class FakePaymentGateway : IPaymentGateway
{
    // Contract with src/UI/NCafe.Web/src/features/cashier/payment.ts (decliningTestCard).
    public const string DecliningToken = "tok_decline";
    public const string DeclineReason = "Card declined (test card).";

    // Contract with src/UI/NCafe.Web/src/features/cashier/payment.ts (refundFailingTestCard). A charge with this token
    // is approved, and the first refund of it fails, so a demo can show Retry refund succeeding.
    public const string RefundFailingToken = "tok_refund_fail";
    public const string RefundFailureReason = "Refund failed (test card).";
    private const string RefundFailingReferencePrefix = "fake-refund-fail-";

    public Task<PaymentResult> Charge(PaymentRequest request, CancellationToken cancellationToken) =>
        Task.FromResult<PaymentResult>(request.Token.Value switch
        {
            DecliningToken => new PaymentResult.Declined(DeclineReason),
            RefundFailingToken => new PaymentResult.Approved($"{RefundFailingReferencePrefix}{request.IdempotencyKey}"),
            _ => new PaymentResult.Approved($"fake-{request.IdempotencyKey}"),
        });

    // The charge's reference carries the test card, so the answer still depends only on the request.
    public Task<RefundResult> Refund(RefundRequest request, CancellationToken cancellationToken) =>
        Task.FromResult<RefundResult>(
            request.ChargeReference.StartsWith(RefundFailingReferencePrefix, StringComparison.Ordinal) && request.Attempt == 1
                ? new RefundResult.Failed(RefundFailureReason)
                : new RefundResult.Refunded($"fake-{request.IdempotencyKey}"));
}
