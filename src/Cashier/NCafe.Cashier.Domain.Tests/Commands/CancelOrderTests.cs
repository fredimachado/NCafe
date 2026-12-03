using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using NCafe.Cashier.Domain.Commands;
using NCafe.Cashier.Domain.Entities;
using NCafe.Cashier.Domain.Events;
using NCafe.Cashier.Domain.Exceptions;
using NCafe.Cashier.Domain.Payments;
using NCafe.Cashier.Domain.ValueObjects;
using NCafe.Core.Domain;
using NCafe.Core.Exceptions;
using NCafe.Core.Repositories;
using System.Collections.Generic;
using System.Net.Http;
using System.Threading;
using ViewPayment = NCafe.Cashier.Domain.ReadModels.PaymentStatus;

namespace NCafe.Cashier.Domain.Tests.Commands;

public class CancelOrderTests
{
    private const long Version = 7;
    private const string Token = "tok_approve";

    private readonly IRepository _repository = A.Fake<IRepository>();
    private readonly IPaymentGateway _gateway = A.Fake<IPaymentGateway>();
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 12, 3, 10, 5, 0, TimeSpan.Zero));
    private readonly CancelOrderHandler _handler;

    // Each fixture's pending event count before its next save: a fixture's own events stay pending.
    private readonly Dictionary<Order, int> _pendingBefore = [];

    // What each Save received, captured during the call: FakeItEasy keeps the reference, not a snapshot.
    private readonly List<(Order Order, Event[] Appended)> _saved = [];

    // Every request the gateway received, in order.
    private readonly List<PaymentRequest> _charged = [];
    private readonly List<RefundRequest> _refunded = [];

    public CancelOrderTests()
    {
        _handler = new CancelOrderHandler(_repository, _gateway, _clock);
        var saves = 0;
        A.CallTo(() => _repository.Save(A<Order>._))
            .Invokes((AggregateRoot saved) => CaptureSave(saved))
            .ReturnsLazily(() => Version + ++saves);
        ChargeAnswers(new PaymentResult.Approved("ref-1"));
        RefundAnswers(new RefundResult.Refunded("refund-1"));
    }

    [Fact]
    public async Task Cancel_Cart_SavesOrderAbandonedAndAsksTheGatewayNothing()
    {
        var order = Tracked(CartOrder(Guid.NewGuid()));
        LoadsAtVersion(order);

        var outcome = await _handler.Handle(new CancelOrder(order.Id, Version), CancellationToken.None);

        var abandoned = _saved.ShouldHaveSingleItem().Appended.ShouldHaveSingleItem().ShouldBeOfType<OrderAbandoned>();
        abandoned.AbandonedAt.ShouldBe(_clock.GetUtcNow());
        outcome.ShouldBe(new CancellationOutcome(Version + 1, ViewPayment.Unpaid, null));
        NoGatewayCalls();
    }

    [Fact]
    public async Task Cancel_UnpaidPlacedOrder_SavesOrderCanceledWithoutRefunding()
    {
        var order = PlacedOrder();
        LoadsAtVersion(order);

        var outcome = await _handler.Handle(new CancelOrder(order.Id, Version), CancellationToken.None);

        var canceled = _saved.ShouldHaveSingleItem().Appended.ShouldHaveSingleItem().ShouldBeOfType<OrderCanceled>();
        canceled.CanceledAt.ShouldBe(_clock.GetUtcNow());
        outcome.ShouldBe(new CancellationOutcome(Version + 1, ViewPayment.Unpaid, null));
        NoGatewayCalls();
    }

    [Fact]
    public async Task Cancel_PaidOrder_SavesTheCancelThenRefundsThePaidAmountOnceWithKeyRefund1()
    {
        var order = PlacedOrder(Paid);
        LoadsAtVersion(order);

        var outcome = await _handler.Handle(new CancelOrder(order.Id, Version), CancellationToken.None);

        _saved.Count.ShouldBe(2);
        _saved[0].Appended.ShouldHaveSingleItem().ShouldBeOfType<OrderCanceled>();
        var refunded = _saved[1].Appended.ShouldHaveSingleItem().ShouldBeOfType<OrderRefunded>();
        (refunded.Attempt, refunded.Amount, refunded.Reference).ShouldBe((1, 9m, "refund-1"));
        _refunded.ShouldHaveSingleItem().ShouldBe(new RefundRequest($"{order.Id:N}-refund-1", 1, "ref-1", 9m));
        _charged.ShouldBeEmpty();
        outcome.ShouldBe(new CancellationOutcome(Version + 2, ViewPayment.Refunded, null));
    }

    [Fact]
    public async Task Cancel_PaidOrder_WhenTheRefundFails_KeepsTheCancelAndReturnsTheReason()
    {
        var order = PlacedOrder(Paid);
        LoadsAtVersion(order);
        RefundAnswers(new RefundResult.Failed("Refund failed."));

        var outcome = await _handler.Handle(new CancelOrder(order.Id, Version), CancellationToken.None);

        _saved.Count.ShouldBe(2);
        _saved[0].Appended.ShouldHaveSingleItem().ShouldBeOfType<OrderCanceled>();
        _saved[1].Appended.ShouldHaveSingleItem().ShouldBeOfType<OrderRefundFailed>().Reason.ShouldBe("Refund failed.");
        order.Status.ShouldBe(OrderStatus.Canceled);
        outcome.ShouldBe(new CancellationOutcome(Version + 2, ViewPayment.RefundFailed, "Refund failed."));
    }

    [Fact]
    public async Task Cancel_StaleVersion_ThrowsBeforeChangingAnything()
    {
        var id = Guid.NewGuid();
        A.CallTo(() => _repository.GetById<Order>(id, Version)).ThrowsAsync(new AggregateConflictException(typeof(Order), id));

        await Should.ThrowAsync<AggregateConflictException>(
            () => _handler.Handle(new CancelOrder(id, Version), CancellationToken.None));

        A.CallTo(() => _repository.Save(A<Order>._)).MustNotHaveHappened();
        NoGatewayCalls();
    }

    [Fact]
    public async Task Cancel_UnknownOrder_ThrowsNotFound()
    {
        var id = Guid.NewGuid();
        A.CallTo(() => _repository.GetById<Order>(id, Version)).Returns((Order)null);

        var exception = await Should.ThrowAsync<OrderNotFoundException>(
            () => _handler.Handle(new CancelOrder(id, Version), CancellationToken.None));

        exception.OrderId.ShouldBe(id);
        A.CallTo(() => _repository.Save(A<Order>._)).MustNotHaveHappened();
        NoGatewayCalls();
    }

    [Fact]
    public async Task Cancel_AlreadyCanceledAndRefunded_ReturnsTheCommandVersionWithoutSavingOrRefunding()
    {
        var order = PlacedOrder(Paid, Canceled, order =>
            order.RecordRefund(order.RefundFor(), new RefundResult.Refunded("refund-1"), _clock.GetUtcNow().AddMinutes(-1)));
        LoadsAtVersion(order);

        var outcome = await _handler.Handle(new CancelOrder(order.Id, Version), CancellationToken.None);

        outcome.ShouldBe(new CancellationOutcome(Version, ViewPayment.Refunded, null));
        A.CallTo(() => _repository.Save(A<Order>._)).MustNotHaveHappened();
        NoGatewayCalls();
    }

    [Fact]
    public async Task Cancel_WhenTheGatewayFails_KeepsTheCancelAndSavesNoRefund()
    {
        var order = PlacedOrder(Paid);
        LoadsAtVersion(order);
        A.CallTo(() => _gateway.Refund(A<RefundRequest>._, A<CancellationToken>._))
            .ThrowsAsync(new HttpRequestException("gateway unreachable"));

        await Should.ThrowAsync<HttpRequestException>(
            () => _handler.Handle(new CancelOrder(order.Id, Version), CancellationToken.None));

        _saved.ShouldHaveSingleItem().Appended.ShouldHaveSingleItem().ShouldBeOfType<OrderCanceled>();
        order.OwesRefund.ShouldBeTrue();
    }

    // Pay stored its request and the gateway approved, but the answer's save was lost. The cancel finds the request on the
    // stream, asks again under the same key and token, and refunds what the gateway took.
    [Fact]
    public async Task Cancel_AfterTheChargeAnswerWasLost_RecordsThePaymentThenRefundsIt()
    {
        var id = Guid.NewGuid();
        var loads = 0;
        A.CallTo(() => _repository.GetById<Order>(id, Version))
            .ReturnsLazily(() => ++loads == 1 ? PlacedOrder(id) : PlacedOrder(id, Requested));
        var saves = 0;
        A.CallTo(() => _repository.Save(A<Order>._))
            .Invokes((AggregateRoot saved) => CaptureSave(saved))
            .ReturnsLazily(() => ++saves == 2
                ? Task.FromException<long>(new InvalidOperationException("the store went away"))
                : Task.FromResult(Version + saves));
        var pay = new PayForOrderHandler(_repository, _gateway, _clock, NullLogger<PayForOrderHandler>.Instance);
        await Should.ThrowAsync<InvalidOperationException>(
            () => pay.Handle(new PayForOrder(id, Token, Version), CancellationToken.None));

        var outcome = await _handler.Handle(new CancelOrder(id, Version), CancellationToken.None);

        _charged.Count.ShouldBe(2);
        _charged[1].ShouldBe(_charged[0]);
        _charged[0].IdempotencyKey.ShouldBe($"{id:N}-1");
        var cancel = _saved.Single(save => save.Appended.OfType<OrderCanceled>().Any()).Appended;
        cancel.Length.ShouldBe(2);
        var paid = cancel[0].ShouldBeOfType<OrderPaid>();
        (paid.Attempt, paid.Reference).ShouldBe((1, "ref-1"));
        cancel[1].ShouldBeOfType<OrderCanceled>();
        _refunded.ShouldHaveSingleItem().ShouldBe(new RefundRequest($"{id:N}-refund-1", 1, "ref-1", 9m));
        outcome.Payment.ShouldBe(ViewPayment.Refunded);
    }

    // Pay's three answer saves lost to Barista's progress, and pay gave up with the answer unstored. A cancel at the latest
    // version charges again under the stored key and refunds once.
    [Fact]
    public async Task Cancel_AfterPayRanOutOfSaves_RecordsTheApprovedChargeThenRefundsIt()
    {
        const long latestVersion = Version + 3;
        var id = Guid.NewGuid();
        A.CallTo(() => _repository.GetById<Order>(id, Version)).ReturnsLazily(() => PlacedOrder(id));
        A.CallTo(() => _repository.GetLatest<Order>(id)).ReturnsLazily(() => PlacedOrder(id, Requested, Started));
        A.CallTo(() => _repository.GetById<Order>(id, latestVersion)).ReturnsLazily(() => PlacedOrder(id, Requested, Started));
        var saves = 0;
        A.CallTo(() => _repository.Save(A<Order>._))
            .Invokes((AggregateRoot saved) => CaptureSave(saved))
            .ReturnsLazily(() => ++saves is >= 2 and <= 4
                ? Task.FromException<long>(new AggregateConflictException(typeof(Order), id))
                : Task.FromResult(Version + saves));
        var pay = new PayForOrderHandler(_repository, _gateway, _clock, NullLogger<PayForOrderHandler>.Instance);
        await Should.ThrowAsync<AggregateConflictException>(
            () => pay.Handle(new PayForOrder(id, Token, Version), CancellationToken.None));

        var outcome = await _handler.Handle(new CancelOrder(id, latestVersion), CancellationToken.None);

        _charged.Count.ShouldBe(2);
        _charged.ShouldAllBe(request => request.IdempotencyKey == $"{id:N}-1");
        var cancel = _saved.Single(save => save.Appended.OfType<OrderCanceled>().Any()).Appended;
        cancel.Select(e => e.GetType()).ShouldBe([typeof(OrderPaid), typeof(OrderCanceled)]);
        _refunded.ShouldHaveSingleItem().IdempotencyKey.ShouldBe($"{id:N}-refund-1");
        outcome.Payment.ShouldBe(ViewPayment.Refunded);
    }

    // Nothing is shared with the process that stored the request: the handler, the repository and the gateway are new,
    // and the order is rebuilt from its events as a load does.
    [Fact]
    public async Task Cancel_InAFreshProcess_ResolvesTheChargeTheStoppedProcessLeft()
    {
        var repository = A.Fake<IRepository>();
        var gateway = A.Fake<IPaymentGateway>();
        A.CallTo(() => gateway.Charge(A<PaymentRequest>._, A<CancellationToken>._)).Returns(new PaymentResult.Approved("ref-1"));
        A.CallTo(() => gateway.Refund(A<RefundRequest>._, A<CancellationToken>._)).Returns(new RefundResult.Refunded("refund-1"));
        A.CallTo(() => repository.Save(A<Order>._)).Returns(Version + 1);
        var order = PlacedOrder(Guid.NewGuid(), order => order.RequestCharge(new PaymentToken(Token), _clock.GetUtcNow()));
        var requested = order.GetPendingEvents().Last().ShouldBeOfType<OrderChargeRequested>();
        (requested.Attempt, requested.Amount, requested.PaymentToken).ShouldBe((1, 9.00m, Token));
        A.CallTo(() => repository.GetById<Order>(order.Id, Version)).Returns(order);
        var handler = new CancelOrderHandler(repository, gateway, new FakeTimeProvider(_clock.GetUtcNow().AddHours(1)));

        var outcome = await handler.Handle(new CancelOrder(order.Id, Version), CancellationToken.None);

        A.CallTo(() => gateway.Charge(
                A<PaymentRequest>.That.IsEqualTo(new PaymentRequest($"{order.Id:N}-1", 9.00m, new PaymentToken(Token))),
                A<CancellationToken>._))
            .MustHaveHappenedOnceExactly()
            .Then(A.CallTo(() => gateway.Refund(A<RefundRequest>._, A<CancellationToken>._)).MustHaveHappenedOnceExactly());
        outcome.Payment.ShouldBe(ViewPayment.Refunded);
    }

    [Fact]
    public async Task Cancel_WhenTheResolvedChargeWasDeclined_CancelsWithoutRefunding()
    {
        var order = PlacedOrder(Requested);
        LoadsAtVersion(order);
        ChargeAnswers(new PaymentResult.Declined("Card declined."));

        var outcome = await _handler.Handle(new CancelOrder(order.Id, Version), CancellationToken.None);

        _saved.ShouldHaveSingleItem().Appended.Select(e => e.GetType())
            .ShouldBe([typeof(OrderPaymentDeclined), typeof(OrderCanceled)]);
        _refunded.ShouldBeEmpty();
        outcome.ShouldBe(new CancellationOutcome(Version + 1, ViewPayment.Declined, null));
    }

    [Fact]
    public async Task Cancel_WhenTheGatewayCannotResolveTheCharge_SavesNothing()
    {
        var order = PlacedOrder(Requested);
        LoadsAtVersion(order);
        A.CallTo(() => _gateway.Charge(A<PaymentRequest>._, A<CancellationToken>._))
            .ThrowsAsync(new HttpRequestException("gateway unreachable"));

        await Should.ThrowAsync<HttpRequestException>(
            () => _handler.Handle(new CancelOrder(order.Id, Version), CancellationToken.None));

        A.CallTo(() => _repository.Save(A<Order>._)).MustNotHaveHappened();
        order.Status.ShouldBe(OrderStatus.Placed);
        order.UnresolvedCharge.ShouldNotBeNull();
    }

    [Fact]
    public async Task Cancel_WhenThePayRecordsTheAnswerFirst_ThrowsVersionConflict()
    {
        var order = PlacedOrder(Requested);
        LoadsAtVersion(order);
        A.CallTo(() => _repository.Save(A<Order>._)).ThrowsAsync(new AggregateConflictException(typeof(Order), order.Id));

        await Should.ThrowAsync<AggregateConflictException>(
            () => _handler.Handle(new CancelOrder(order.Id, Version), CancellationToken.None));

        _refunded.ShouldBeEmpty();
    }

    private void ChargeAnswers(PaymentResult result) =>
        A.CallTo(() => _gateway.Charge(A<PaymentRequest>._, A<CancellationToken>._))
            .Invokes((PaymentRequest request, CancellationToken _) => _charged.Add(request))
            .Returns(result);

    private void RefundAnswers(RefundResult result) =>
        A.CallTo(() => _gateway.Refund(A<RefundRequest>._, A<CancellationToken>._))
            .Invokes((RefundRequest request, CancellationToken _) => _refunded.Add(request))
            .Returns(result);

    private void NoGatewayCalls()
    {
        A.CallTo(() => _gateway.Charge(A<PaymentRequest>._, A<CancellationToken>._)).MustNotHaveHappened();
        A.CallTo(() => _gateway.Refund(A<RefundRequest>._, A<CancellationToken>._)).MustNotHaveHappened();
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

    private void Requested(Order order) =>
        order.RequestCharge(new PaymentToken(Token), _clock.GetUtcNow().AddMinutes(-3));

    private void Paid(Order order) =>
        order.RecordPayment(order.RequestCharge(new PaymentToken(Token), _clock.GetUtcNow().AddMinutes(-3)).Charge,
            new PaymentResult.Approved("ref-1"), _clock.GetUtcNow().AddMinutes(-3));

    private void Started(Order order) => order.StartPreparation(_clock.GetUtcNow().AddMinutes(-2), remake: 0);

    private void Canceled(Order order) => order.Cancel(_clock.GetUtcNow().AddMinutes(-2));

    private Order PlacedOrder(params Action<Order>[] then) => PlacedOrder(Guid.NewGuid(), then);

    // A fresh aggregate per call, with a 9.00 total: its events stay pending (only Infrastructure clears them), so a
    // test counts what the handler appended after the fixture's own events.
    private Order PlacedOrder(Guid id, params Action<Order>[] then)
    {
        var order = CartOrder(id);
        order.PlaceOrder(new Customer("Ana"), _clock.GetUtcNow().AddMinutes(-4));
        foreach (var step in then)
        {
            step(order);
        }

        return Tracked(order);
    }

    private Order CartOrder(Guid id)
    {
        var order = new Order(id, "cashier-1", _clock.GetUtcNow().AddMinutes(-5));
        order.AddItem(new OrderItem(Guid.NewGuid(), "Latte", 2, 4.5m));
        return order;
    }

    private Order Tracked(Order order)
    {
        _pendingBefore[order] = order.GetPendingEvents().Count;
        return order;
    }
}
