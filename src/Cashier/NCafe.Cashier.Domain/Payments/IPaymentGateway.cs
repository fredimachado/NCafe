using NCafe.Cashier.Domain.ValueObjects;

namespace NCafe.Cashier.Domain.Payments;

// The port to whatever collects the money. The composition root picks the adapter.
public interface IPaymentGateway
{
    // Idempotent per IdempotencyKey: the same key and token answer the first result and collect nothing more.
    // The answer is final. A gateway that cannot be reached throws, and nothing is recorded.
    Task<PaymentResult> Charge(PaymentRequest request, CancellationToken cancellationToken);
}

public sealed record PaymentRequest(string IdempotencyKey, decimal Amount, PaymentToken Token);
