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

public class PayForOrderTests
{
    private const long Version = 7;
    private const string Token = "tok_approve";

    private readonly IRepository _repository = A.Fake<IRepository>();
    private readonly IPaymentGateway _gateway = A.Fake<IPaymentGateway>();
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 12, 3, 10, 5, 0, TimeSpan.Zero));
    private readonly PayForOrderHandler _handler;

    // Each fixture's pending event count before the handler ran: a fixture's own events stay pending.
    private readonly Dictionary<Order, int> _pendingBefore = [];

    // What each Save received, captured during the call: FakeItEasy keeps the reference, not a snapshot.
    private readonly List<(Order Order, Event[] Appended)> _saved = [];

    // Every request the gateway received, in order.
    private readonly List<PaymentRequest> _charged = [];

    public PayForOrderTests()
    {
        _handler = new PayForOrderHandler(_repository, _gateway, _clock, NullLogger<PayForOrderHandler>.Instance);
        A.CallTo(() => _repository.Save(A<Order>._)).Invokes((AggregateRoot saved) => CaptureSave(saved)).Returns(Version + 1);
        Answers(new PaymentResult.Approved("ref-1"));
    }

    [Fact]
    public async Task Pay_PlacedOrder_ChargesTheTotalOnceAndSavesOrderPaid()
    {
        var order = PlacedOrder();
        LoadsAtVersion(order);
        A.CallTo(() => _repository.Save(order)).Invokes((AggregateRoot saved) => CaptureSave(saved)).Returns(Version + 3);

        var outcome = await _handler.Handle(new PayForOrder(order.Id, Token, Version), CancellationToken.None);

        _charged.ShouldHaveSingleItem().ShouldBe(new PaymentRequest($"{order.Id:N}-1", 9m, new PaymentToken(Token)));
        var (saved, appended) = _saved.ShouldHaveSingleItem();
        saved.ShouldBeSameAs(order);
        var paid = appended.ShouldHaveSingleItem().ShouldBeOfType<OrderPaid>();
        paid.Attempt.ShouldBe(1);
        paid.Amount.ShouldBe(9m);
        paid.Reference.ShouldBe("ref-1");
        paid.PaidAt.ShouldBe(_clock.GetUtcNow());
        outcome.ShouldBe(new PaymentOutcome(Version + 3, ViewPayment.Paid, null));
    }

    [Fact]
    public async Task Pay_Declined_SavesTheDeclineAndReturnsItsReason()
    {
        var order = PlacedOrder();
        LoadsAtVersion(order);
        Answers(new PaymentResult.Declined("Card declined."));

        var outcome = await _handler.Handle(new PayForOrder(order.Id, Token, Version), CancellationToken.None);

        var declined = _saved.ShouldHaveSingleItem().Appended.ShouldHaveSingleItem().ShouldBeOfType<OrderPaymentDeclined>();
        declined.Attempt.ShouldBe(1);
        declined.Reason.ShouldBe("Card declined.");
        declined.DeclinedAt.ShouldBe(_clock.GetUtcNow());
        outcome.ShouldBe(new PaymentOutcome(Version + 1, ViewPayment.Declined, "Card declined."));
    }

    [Fact]
    public async Task Pay_AlreadyPaid_ReturnsPaidAtTheCommandVersionWithoutChargingOrSaving()
    {
        var order = PlacedOrder(Paid);
        LoadsAtVersion(order);

        var outcome = await _handler.Handle(new PayForOrder(order.Id, Token, Version), CancellationToken.None);

        outcome.ShouldBe(new PaymentOutcome(Version, ViewPayment.Paid, null));
        _charged.ShouldBeEmpty();
        A.CallTo(() => _repository.Save(A<Order>._)).MustNotHaveHappened();
    }

    [Fact]
    public async Task Pay_StaleVersion_ThrowsBeforeCharging()
    {
        var id = Guid.NewGuid();
        A.CallTo(() => _repository.GetById<Order>(id, Version)).ThrowsAsync(new AggregateConflictException(typeof(Order), id));

        await Should.ThrowAsync<AggregateConflictException>(
            () => _handler.Handle(new PayForOrder(id, Token, Version), CancellationToken.None));

        _charged.ShouldBeEmpty();
        A.CallTo(() => _repository.Save(A<Order>._)).MustNotHaveHappened();
    }

    [Fact]
    public async Task Pay_UnknownOrder_ThrowsNotFoundWithoutCharging()
    {
        var id = Guid.NewGuid();
        A.CallTo(() => _repository.GetById<Order>(id, Version)).Returns((Order)null);

        var exception = await Should.ThrowAsync<OrderNotFoundException>(
            () => _handler.Handle(new PayForOrder(id, Token, Version), CancellationToken.None));

        exception.OrderId.ShouldBe(id);
        _charged.ShouldBeEmpty();
        A.CallTo(() => _repository.Save(A<Order>._)).MustNotHaveHappened();
    }

    [Fact]
    public async Task Pay_NewOrder_ThrowsCannotPayWithoutCharging()
    {
        var order = new Order(Guid.NewGuid(), "cashier-1", _clock.GetUtcNow());
        order.AddItem(new OrderItem(Guid.NewGuid(), "Latte", 1, 4m));
        LoadsAtVersion(order);

        var exception = await Should.ThrowAsync<CannotPayOrderException>(
            () => _handler.Handle(new PayForOrder(order.Id, Token, Version), CancellationToken.None));

        exception.OrderId.ShouldBe(order.Id);
        _charged.ShouldBeEmpty();
        A.CallTo(() => _repository.Save(A<Order>._)).MustNotHaveHappened();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Pay_BlankToken_ThrowsInvalidPaymentTokenBeforeLoading(string token)
    {
        var id = Guid.NewGuid();

        await Should.ThrowAsync<InvalidPaymentTokenException>(
            () => _handler.Handle(new PayForOrder(id, token, Version), CancellationToken.None));

        A.CallTo(() => _repository.GetById<Order>(A<Guid>._, A<long>._)).MustNotHaveHappened();
        _charged.ShouldBeEmpty();
    }

    [Fact]
    public async Task Pay_WhenTheGatewayFails_SavesNothing()
    {
        var order = PlacedOrder();
        LoadsAtVersion(order);
        A.CallTo(() => _gateway.Charge(A<PaymentRequest>._, A<CancellationToken>._))
            .ThrowsAsync(new HttpRequestException("gateway unreachable"));

        await Should.ThrowAsync<HttpRequestException>(
            () => _handler.Handle(new PayForOrder(order.Id, Token, Version), CancellationToken.None));

        A.CallTo(() => _repository.Save(A<Order>._)).MustNotHaveHappened();
    }

    [Fact]
    public async Task Pay_WhenTheSaveLosesToBaristaProgress_RecordsTheSameAnswerOnTheLatestRevision()
    {
        var first = PlacedOrder();
        LoadsAtVersion(first);
        var latest = PlacedOrder(first.Id, order => order.StartPreparation(_clock.GetUtcNow()));
        A.CallTo(() => _repository.GetLatest<Order>(first.Id)).Returns(latest);
        var saves = 0;
        A.CallTo(() => _repository.Save(A<Order>._))
            .Invokes((AggregateRoot saved) => CaptureSave(saved))
            .ReturnsLazily(() => ++saves == 1
                ? Task.FromException<long>(new AggregateConflictException(typeof(Order), first.Id))
                : Task.FromResult(Version + 2));

        var outcome = await _handler.Handle(new PayForOrder(first.Id, Token, Version), CancellationToken.None);

        _charged.ShouldHaveSingleItem();
        _saved.Count.ShouldBe(2);
        var (saved, appended) = _saved.Last();
        saved.ShouldBeSameAs(latest);
        appended.ShouldHaveSingleItem().ShouldBeOfType<OrderPaid>().Attempt.ShouldBe(1);
        saved.Status.ShouldBe(OrderStatus.Preparing);
        outcome.ShouldBe(new PaymentOutcome(Version + 2, ViewPayment.Paid, null));
    }

    [Fact]
    public async Task Pay_WhenAnotherRequestRecordedTheAttempt_ThrowsVersionConflict()
    {
        var first = PlacedOrder();
        LoadsAtVersion(first);
        A.CallTo(() => _repository.GetLatest<Order>(first.Id)).Returns(PlacedOrder(first.Id, Paid));
        A.CallTo(() => _repository.Save(A<Order>._)).ThrowsAsync(new AggregateConflictException(typeof(Order), first.Id));

        await Should.ThrowAsync<AggregateConflictException>(
            () => _handler.Handle(new PayForOrder(first.Id, Token, Version), CancellationToken.None));

        _charged.ShouldHaveSingleItem();
        A.CallTo(() => _repository.Save(A<Order>._)).MustHaveHappenedOnceExactly();
    }

    [Fact]
    public async Task Pay_WhenEverySaveConflicts_RethrowsAfterThreeSaves()
    {
        var first = PlacedOrder();
        LoadsAtVersion(first);
        A.CallTo(() => _repository.GetLatest<Order>(first.Id)).ReturnsLazily(() => PlacedOrder(first.Id));
        A.CallTo(() => _repository.Save(A<Order>._)).ThrowsAsync(new AggregateConflictException(typeof(Order), first.Id));

        await Should.ThrowAsync<AggregateConflictException>(
            () => _handler.Handle(new PayForOrder(first.Id, Token, Version), CancellationToken.None));

        _charged.ShouldHaveSingleItem();
        A.CallTo(() => _repository.Save(A<Order>._)).MustHaveHappened(3, Times.Exactly);
        A.CallTo(() => _repository.GetLatest<Order>(first.Id)).MustHaveHappenedTwiceExactly();
    }

    [Fact]
    public async Task Pay_AfterALostSave_ChargesAgainWithTheSameKey()
    {
        var id = Guid.NewGuid();
        A.CallTo(() => _repository.GetById<Order>(id, Version)).ReturnsLazily(() => PlacedOrder(id));
        var saves = 0;
        A.CallTo(() => _repository.Save(A<Order>._))
            .ReturnsLazily(() => ++saves == 1
                ? Task.FromException<long>(new InvalidOperationException("the store went away"))
                : Task.FromResult(Version + 1));

        await Should.ThrowAsync<InvalidOperationException>(
            () => _handler.Handle(new PayForOrder(id, Token, Version), CancellationToken.None));
        _clock.Advance(TimeSpan.FromMinutes(1));
        await _handler.Handle(new PayForOrder(id, Token, Version), CancellationToken.None);

        _charged.Count.ShouldBe(2);
        _charged[1].IdempotencyKey.ShouldBe(_charged[0].IdempotencyKey);
        _charged[0].IdempotencyKey.ShouldBe($"{id:N}-1");
    }

    private void Answers(PaymentResult result) =>
        A.CallTo(() => _gateway.Charge(A<PaymentRequest>._, A<CancellationToken>._))
            .Invokes((PaymentRequest request, CancellationToken _) => _charged.Add(request))
            .Returns(result);

    private void LoadsAtVersion(Order order) =>
        A.CallTo(() => _repository.GetById<Order>(order.Id, Version)).Returns(order);

    private void CaptureSave(AggregateRoot saved)
    {
        var order = (Order)saved;
        _saved.Add((order, order.GetPendingEvents().Skip(_pendingBefore[order]).ToArray()));
    }

    private void Paid(Order order) =>
        order.RecordPayment(order.ChargeFor(), new PaymentResult.Approved("ref-0"), _clock.GetUtcNow().AddMinutes(-1));

    private Order PlacedOrder(params Action<Order>[] then) => PlacedOrder(Guid.NewGuid(), then);

    // A fresh aggregate per call, with a 9.00 total: its events stay pending (only Infrastructure clears them), so a
    // test counts what the handler appended after the fixture's own events.
    private Order PlacedOrder(Guid id, params Action<Order>[] then)
    {
        var now = _clock.GetUtcNow();
        var order = new Order(id, "cashier-1", now.AddMinutes(-5));
        order.AddItem(new OrderItem(Guid.NewGuid(), "Latte", 2, 4.5m));
        order.PlaceOrder(new Customer("Ana"), now.AddMinutes(-4));
        foreach (var step in then)
        {
            step(order);
        }

        _pendingBefore[order] = order.GetPendingEvents().Count;
        return order;
    }
}
