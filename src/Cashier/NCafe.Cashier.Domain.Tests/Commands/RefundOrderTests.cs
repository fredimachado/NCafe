using Microsoft.Extensions.Time.Testing;
using NCafe.Cashier.Domain.Commands;
using NCafe.Cashier.Domain.Entities;
using NCafe.Cashier.Domain.Events;
using NCafe.Cashier.Domain.Exceptions;
using NCafe.Cashier.Domain.Payments;
using NCafe.Cashier.Domain.ValueObjects;
using NCafe.Core.Domain;
using NCafe.Core.Repositories;
using System.Collections.Generic;
using System.Threading;
using ViewPayment = NCafe.Cashier.Domain.ReadModels.PaymentStatus;

namespace NCafe.Cashier.Domain.Tests.Commands;

public class RefundOrderTests
{
    private const long Version = 9;

    private readonly IRepository _repository = A.Fake<IRepository>();
    private readonly IPaymentGateway _gateway = A.Fake<IPaymentGateway>();
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 12, 3, 10, 5, 0, TimeSpan.Zero));
    private readonly RefundOrderHandler _handler;

    // Each fixture's pending event count before its next save: a fixture's own events stay pending.
    private readonly Dictionary<Order, int> _pendingBefore = [];

    // What each Save received, captured during the call: FakeItEasy keeps the reference, not a snapshot.
    private readonly List<(Order Order, Event[] Appended)> _saved = [];

    // Every refund the gateway was asked for, in order.
    private readonly List<RefundRequest> _refunded = [];

    public RefundOrderTests()
    {
        _handler = new RefundOrderHandler(_repository, _gateway, _clock);
        A.CallTo(() => _repository.Save(A<Order>._)).Invokes((AggregateRoot saved) => CaptureSave(saved)).Returns(Version + 1);
        A.CallTo(() => _gateway.Refund(A<RefundRequest>._, A<CancellationToken>._))
            .Invokes((RefundRequest request, CancellationToken _) => _refunded.Add(request))
            .Returns(new RefundResult.Refunded("refund-2"));
    }

    [Fact]
    public async Task Refund_AfterAFailedRefund_RefundsAttemptTwoWithANewKey()
    {
        var order = CanceledPaidOrder(Guid.NewGuid(), FailedRefund);
        LoadsAtVersion(order);

        var outcome = await _handler.Handle(new RefundOrder(order.Id, Version), CancellationToken.None);

        _refunded.ShouldHaveSingleItem().ShouldBe(new RefundRequest($"{order.Id:N}-refund-2", 2, "ref-1", 9m));
        var refunded = _saved.ShouldHaveSingleItem().Appended.ShouldHaveSingleItem().ShouldBeOfType<OrderRefunded>();
        (refunded.Attempt, refunded.Amount, refunded.Reference, refunded.RefundedAt).ShouldBe((2, 9m, "refund-2", _clock.GetUtcNow()));
        outcome.ShouldBe(new CancellationOutcome(Version + 1, ViewPayment.Refunded, null));
    }

    // The answer's save was lost, so the stream still owes attempt 2: the next try asks under the same key and the
    // gateway, idempotent per key, answers its first result without returning the money twice.
    [Fact]
    public async Task Refund_AfterALostSave_RefundsAgainWithTheSameKey()
    {
        var id = Guid.NewGuid();
        A.CallTo(() => _repository.GetById<Order>(id, Version)).ReturnsLazily(() => CanceledPaidOrder(id, FailedRefund));
        var saves = 0;
        A.CallTo(() => _repository.Save(A<Order>._))
            .ReturnsLazily(() => ++saves == 1
                ? Task.FromException<long>(new InvalidOperationException("the store went away"))
                : Task.FromResult(Version + 1));

        await Should.ThrowAsync<InvalidOperationException>(
            () => _handler.Handle(new RefundOrder(id, Version), CancellationToken.None));
        _clock.Advance(TimeSpan.FromMinutes(1));
        await _handler.Handle(new RefundOrder(id, Version), CancellationToken.None);

        _refunded.Count.ShouldBe(2);
        _refunded[1].ShouldBe(_refunded[0]);
        _refunded[0].IdempotencyKey.ShouldBe($"{id:N}-refund-2");
    }

    [Fact]
    public async Task Refund_NotCanceled_ThrowsCannotRefundWithoutCallingTheGateway()
    {
        var order = Tracked(PlacedOrder(Guid.NewGuid(), Paid));
        LoadsAtVersion(order);

        var exception = await Should.ThrowAsync<CannotRefundOrderException>(
            () => _handler.Handle(new RefundOrder(order.Id, Version), CancellationToken.None));

        exception.OrderId.ShouldBe(order.Id);
        _refunded.ShouldBeEmpty();
        A.CallTo(() => _repository.Save(A<Order>._)).MustNotHaveHappened();
    }

    [Fact]
    public async Task Refund_NothingOwed_ReturnsTheCommandVersionWithoutCallingTheGateway()
    {
        var order = Tracked(PlacedOrder(Guid.NewGuid(), Canceled));
        LoadsAtVersion(order);

        var outcome = await _handler.Handle(new RefundOrder(order.Id, Version), CancellationToken.None);

        outcome.ShouldBe(new CancellationOutcome(Version, ViewPayment.Unpaid, null));
        _refunded.ShouldBeEmpty();
        A.CallTo(() => _repository.Save(A<Order>._)).MustNotHaveHappened();
    }

    private void LoadsAtVersion(Order order) =>
        A.CallTo(() => _repository.GetById<Order>(order.Id, Version)).Returns(order);

    // Only the events raised since this order's previous save: the fake repository never clears pending events.
    private void CaptureSave(AggregateRoot saved)
    {
        var order = (Order)saved;
        var pending = order.GetPendingEvents();
        _saved.Add((order, pending.Skip(_pendingBefore[order]).ToArray()));
        _pendingBefore[order] = pending.Count;
    }

    private void Paid(Order order) =>
        order.RecordPayment(order.RequestCharge(new PaymentToken("tok_approve"), _clock.GetUtcNow().AddMinutes(-4)).Charge,
            new PaymentResult.Approved("ref-1"), _clock.GetUtcNow().AddMinutes(-4));

    private void Canceled(Order order) => order.Cancel(_clock.GetUtcNow().AddMinutes(-3));

    private void FailedRefund(Order order) =>
        order.RecordRefund(order.RefundFor(), new RefundResult.Failed("Refund failed."), _clock.GetUtcNow().AddMinutes(-2));

    private Order CanceledPaidOrder(Guid id, params Action<Order>[] then) =>
        Tracked(PlacedOrder(id, [Paid, Canceled, .. then]));

    // A fresh aggregate per call, with a 9.00 total: its events stay pending (only Infrastructure clears them), so a
    // test counts what the handler appended after the fixture's own events.
    private Order PlacedOrder(Guid id, params Action<Order>[] then)
    {
        var order = new Order(id, "cashier-1", _clock.GetUtcNow().AddMinutes(-6));
        order.AddItem(new OrderItem(Guid.NewGuid(), "Latte", 2, 4.5m));
        order.PlaceOrder(new Customer("Ana"), _clock.GetUtcNow().AddMinutes(-5));
        foreach (var step in then)
        {
            step(order);
        }

        return order;
    }

    private Order Tracked(Order order)
    {
        _pendingBefore[order] = order.GetPendingEvents().Count;
        return order;
    }
}
