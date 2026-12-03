using MediatR;
using Microsoft.Extensions.Logging;
using NCafe.Cashier.Domain.Entities;
using NCafe.Cashier.Domain.Exceptions;
using NCafe.Cashier.Domain.Payments;
using NCafe.Cashier.Domain.ValueObjects;
using NCafe.Core.Exceptions;
using NCafe.Core.Repositories;
using System.Text.Json.Serialization;

namespace NCafe.Cashier.Domain.Commands;

public sealed record PaymentOutcome(long Version, ReadModels.PaymentStatus Payment, string DeclineReason);

// JsonRequired: a body without version is a 400, not a write at revision 0.
public record PayForOrder(Guid OrderId, string PaymentToken, [property: JsonRequired] long Version) : IRequest<PaymentOutcome>;

internal sealed class PayForOrderHandler(
    IRepository repository, IPaymentGateway gateway, TimeProvider timeProvider, ILogger<PayForOrderHandler> logger)
    : IRequestHandler<PayForOrder, PaymentOutcome>
{
    // The same bound as OrderProgress.MaxAttempts: a conflict here is almost always Barista's progress landing.
    internal const int MaxSaves = 3;

    public async Task<PaymentOutcome> Handle(PayForOrder command, CancellationToken cancellationToken)
    {
        var token = new PaymentToken(command.PaymentToken);
        var order = await repository.GetById<Order>(command.OrderId, command.Version)
            ?? throw new OrderNotFoundException(command.OrderId);

        var pendingBefore = order.GetPendingEvents().Count;
        if (order.RequestCharge(token, timeProvider.GetUtcNow()) is not { } requested)
        {
            return new PaymentOutcome(command.Version, ReadModels.PaymentStatus.Paid, null);
        }

        // A new request is stored before the gateway is asked, so an answer lost after this line is found again by the
        // next pay or a cancel. A conflict here charged nothing: it is the screen's 409. An attempt already requested and
        // unresolved raised nothing, and is sent again as stored.
        if (order.GetPendingEvents().Count > pendingBefore)
        {
            await repository.Save(order);
        }

        var charge = requested.Charge;
        var result = await gateway.Charge(requested.ToRequest(), cancellationToken);
        var recordedAt = timeProvider.GetUtcNow();
        for (var save = 1; ; save++)
        {
            order.RecordPayment(charge, result, recordedAt);
            try
            {
                return Outcome(await repository.Save(order), result);
            }
            catch (AggregateConflictException) when (save < MaxSaves)
            {
                // The screen's version decided the charge, and the gateway has answered. Barista's progress landing
                // meanwhile must not lose that answer, so it is recorded on the latest revision, unless another request
                // or a cancel already recorded this attempt.
                order = await repository.GetLatest<Order>(command.OrderId);
                if (order is null || !order.AwaitsPayment(charge))
                {
                    throw;
                }

                logger.LogInformation(
                    "Order {OrderId} changed while recording payment attempt {Attempt}; recording it on the latest revision (save {Save} of {MaxSaves}).",
                    command.OrderId, charge.Attempt, save, MaxSaves);
            }
        }
    }

    private static PaymentOutcome Outcome(long version, PaymentResult result) => result switch
    {
        PaymentResult.Approved => new PaymentOutcome(version, ReadModels.PaymentStatus.Paid, null),
        PaymentResult.Declined declined => new PaymentOutcome(version, ReadModels.PaymentStatus.Declined, declined.Reason),
        _ => throw new ArgumentOutOfRangeException(nameof(result)),
    };
}
