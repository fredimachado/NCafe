using NCafe.Cashier.Domain.ValueObjects;

namespace NCafe.Cashier.Domain.Payments;

// The port to whatever collects the money. The composition root picks the adapter.
public interface IPaymentGateway
{
    // Idempotent per IdempotencyKey: the same key and token answer the first result and collect nothing more.
    // The answer is final. A gateway that cannot be reached throws, and nothing is recorded.
    Task<PaymentResult> Charge(PaymentRequest request, CancellationToken cancellationToken);

    // Idempotent per IdempotencyKey like Charge. The answer is final; a gateway that cannot be reached throws.
    Task<RefundResult> Refund(RefundRequest request, CancellationToken cancellationToken);
}

public sealed record PaymentRequest(string IdempotencyKey, decimal Amount, PaymentToken Token);

// Attempt numbers the order's refund and the key is derived from it. A real adapter sends key, reference and amount;
// the fake reads Attempt to fail a refund-failing test charge once.
public sealed record RefundRequest(string IdempotencyKey, int Attempt, string ChargeReference, decimal Amount);
