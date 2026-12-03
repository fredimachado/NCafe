using MediatR;
using NCafe.Cashier.Domain.Entities;
using NCafe.Cashier.Domain.Exceptions;
using NCafe.Cashier.Domain.Payments;
using NCafe.Core.Repositories;
using System.Text.Json.Serialization;

namespace NCafe.Cashier.Domain.Commands;

public sealed record CancellationOutcome(long Version, ReadModels.PaymentStatus Payment, string RefundFailureReason);

// JsonRequired: a body without version is a 400, not a write at revision 0.
public record CancelOrder(Guid OrderId, [property: JsonRequired] long Version) : IRequest<CancellationOutcome>;

internal sealed class CancelOrderHandler(IRepository repository, IPaymentGateway gateway, TimeProvider timeProvider)
    : IRequestHandler<CancelOrder, CancellationOutcome>
{
    public async Task<CancellationOutcome> Handle(CancelOrder command, CancellationToken cancellationToken)
    {
        var order = await repository.GetById<Order>(command.OrderId, command.Version)
            ?? throw new OrderNotFoundException(command.OrderId);

        var pendingBefore = order.GetPendingEvents().Count;
        var now = timeProvider.GetUtcNow();
        if (order.UnresolvedCharge is { } unresolved)
        {
            // The gateway may have taken the money and its answer was never stored. Asking again under the same key and
            // token collects nothing more and returns the first answer, which is stored with the cancel so the refund is
            // decided on it. If the first call never reached the gateway (the process stopped after the request's save,
            // or the call threw), this call is the first charge, and the refund that follows returns it. A gateway that
            // cannot be reached throws here, and nothing is saved: whether money moved is unknown.
            var answer = await gateway.Charge(unresolved.ToRequest(), cancellationToken);
            order.RecordPayment(unresolved.Charge, answer, now);
        }

        order.Cancel(now);
        // One append: the answer and the cancel. A conflict is the screen's 409; the next cancel finds the answer stored or
        // asks again under the same key.
        var version = order.GetPendingEvents().Count > pendingBefore ? await repository.Save(order) : command.Version;

        // A cart was never paid. A canceled order settles what it owes, also when this cancel changed nothing.
        return order.Status == OrderStatus.Abandoned
            ? OrderRefund.Outcome(version, order)
            : await OrderRefund.Settle(repository, gateway, timeProvider, order, version, cancellationToken);
    }
}
