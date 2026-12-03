using NCafe.Cashier.Domain.Payments;

namespace NCafe.Cashier.Api.Payments;

// Stateless: the answer depends only on the request. A charge sent again gets the same answer on any instance and after
// a restart, and a demo user or a test makes a charge fail by choosing the token.
public sealed class FakePaymentGateway : IPaymentGateway
{
    // Contract with src/UI/NCafe.Web/src/features/cashier/payment.ts (decliningTestCard).
    public const string DecliningToken = "tok_decline";
    public const string DeclineReason = "Card declined (test card).";

    public Task<PaymentResult> Charge(PaymentRequest request, CancellationToken cancellationToken) =>
        Task.FromResult<PaymentResult>(request.Token.Value == DecliningToken
            ? new PaymentResult.Declined(DeclineReason)
            : new PaymentResult.Approved($"fake-{request.IdempotencyKey}"));
}
