using MediatR;
using NCafe.Cashier.Domain.Entities;
using NCafe.Cashier.Domain.Exceptions;
using NCafe.Cashier.Domain.Payments;
using NCafe.Core.Repositories;
using System.Text.Json.Serialization;

namespace NCafe.Cashier.Domain.Commands;

// JsonRequired: a body without version is a 400, not a write at revision 0.
public record RefundOrder(Guid OrderId, [property: JsonRequired] long Version) : IRequest<CancellationOutcome>;

// Retries a refund that failed or whose answer was lost. It needs no resolve step: a canceled order never holds an
// unresolved charge, because the cancel stored its answer first.
internal sealed class RefundOrderHandler(IRepository repository, IPaymentGateway gateway, TimeProvider timeProvider)
    : IRequestHandler<RefundOrder, CancellationOutcome>
{
    public async Task<CancellationOutcome> Handle(RefundOrder command, CancellationToken cancellationToken)
    {
        var order = await repository.GetById<Order>(command.OrderId, command.Version)
            ?? throw new OrderNotFoundException(command.OrderId);

        return await OrderRefund.Settle(repository, gateway, timeProvider, order, command.Version, cancellationToken);
    }
}

internal static class OrderRefund
{
    // Throws CannotRefundOrderException unless the order is canceled. A gateway that cannot be reached throws, and the
    // order keeps owing the refund.
    public static async Task<CancellationOutcome> Settle(IRepository repository, IPaymentGateway gateway,
        TimeProvider timeProvider, Order order, long version, CancellationToken cancellationToken)
    {
        if (order.RefundFor() is not { } refund)
        {
            return Outcome(version, order);
        }

        var result = await gateway.Refund(
            new RefundRequest(refund.IdempotencyKey, refund.Attempt, refund.ChargeReference, refund.Amount), cancellationToken);
        order.RecordRefund(refund, result, timeProvider.GetUtcNow());

        // No reload: after a cancel only another refund appends (Barista's progress changes nothing, and a late pay answer
        // finds its charge resolved), so a conflict means this answer must not be recorded at this revision. The attempt
        // stays unrecorded, so the next try reuses its key and gets the same answer.
        return Outcome(await repository.Save(order), order);
    }

    public static CancellationOutcome Outcome(long version, Order order) => new(version, order.Payment switch
    {
        PaymentStatus.Unpaid => ReadModels.PaymentStatus.Unpaid,
        PaymentStatus.Declined => ReadModels.PaymentStatus.Declined,
        PaymentStatus.Paid => ReadModels.PaymentStatus.Paid,
        PaymentStatus.RefundFailed => ReadModels.PaymentStatus.RefundFailed,
        PaymentStatus.Refunded => ReadModels.PaymentStatus.Refunded,
        _ => throw new ArgumentOutOfRangeException(nameof(order), order.Payment, "Unknown payment status."),
    }, order.RefundFailureReason);
}
