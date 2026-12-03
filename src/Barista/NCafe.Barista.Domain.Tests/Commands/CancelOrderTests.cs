using Microsoft.Extensions.Logging.Abstractions;
using NCafe.Barista.Domain.Commands;
using NCafe.Barista.Domain.Entities;
using NCafe.Barista.Domain.Events;
using NCafe.Core.Exceptions;
using NCafe.Core.Repositories;
using System.Threading;

namespace NCafe.Barista.Domain.Tests.Commands;

public class CancelOrderTests
{
    private readonly IRepository _repository = A.Fake<IRepository>();
    private readonly CancelOrder _command = new(Guid.NewGuid(), DateTimeOffset.UnixEpoch);

    [Fact]
    public async Task Cancel_UnknownOrder_SavesACanceledBeforePlacedStream()
    {
        A.CallTo(() => _repository.GetLatest<BaristaOrder>(_command.OrderId)).Returns((BaristaOrder)null);

        var result = await HandleCancel(_repository, _command);

        result.ShouldBe(CancelOrderResult.CanceledBeforePlaced);
        A.CallTo(() => _repository.Save(A<BaristaOrder>.That.Matches(o => o.Id == _command.OrderId
            && o.GetPendingEvents().Single() is OrderCanceledBeforePlaced
            && o.CanceledAt == _command.CanceledAt))).MustHaveHappenedOnceExactly();
    }

    [Fact]
    public async Task Cancel_KnownOrder_SavesOrderCanceled()
    {
        var placed = NewOrder(_command.OrderId);
        A.CallTo(() => _repository.GetLatest<BaristaOrder>(_command.OrderId)).Returns(placed);

        var result = await HandleCancel(_repository, _command);

        result.ShouldBe(CancelOrderResult.Canceled);
        A.CallTo(() => _repository.Save(placed)).MustHaveHappenedOnceExactly();
        placed.GetPendingEvents().Last().ShouldBeOfType<OrderCanceled>().CanceledAt.ShouldBe(_command.CanceledAt);
    }

    [Fact]
    public async Task Cancel_WhenThePlacementLandsFirst_ReloadsAndCancelsThePlacedOrder()
    {
        var placed = NewOrder(_command.OrderId);
        A.CallTo(() => _repository.GetLatest<BaristaOrder>(_command.OrderId))
            .ReturnsNextFromSequence(null, placed);
        A.CallTo(() => _repository.Save(A<BaristaOrder>.That.Matches(o => o.OrderPlacedAt == null)))
            .ThrowsAsync(NewConflict());

        var result = await HandleCancel(_repository, _command);

        result.ShouldBe(CancelOrderResult.Canceled);
        A.CallTo(() => _repository.GetLatest<BaristaOrder>(_command.OrderId)).MustHaveHappenedTwiceExactly();
        A.CallTo(() => _repository.Save(placed)).MustHaveHappenedOnceExactly();
        placed.GetPendingEvents().Last().ShouldBeOfType<OrderCanceled>();
    }

    [Fact]
    public async Task Cancel_WhenACompletionLandsFirst_ReloadsAndCancels()
    {
        var placed = NewOrder(_command.OrderId);
        var completed = NewOrder(_command.OrderId);
        completed.CompletePreparation();
        A.CallTo(() => _repository.GetLatest<BaristaOrder>(_command.OrderId))
            .ReturnsNextFromSequence(placed, completed);
        A.CallTo(() => _repository.Save(placed)).ThrowsAsync(NewConflict());

        var result = await HandleCancel(_repository, _command);

        result.ShouldBe(CancelOrderResult.Canceled);
        A.CallTo(() => _repository.GetLatest<BaristaOrder>(_command.OrderId)).MustHaveHappenedTwiceExactly();
        A.CallTo(() => _repository.Save(completed)).MustHaveHappenedOnceExactly();
        completed.IsCompleted.ShouldBeTrue();
        completed.GetPendingEvents().Last().ShouldBeOfType<OrderCanceled>();
    }

    [Fact]
    public async Task Cancel_WhenEverySaveConflicts_RethrowsAfterThreeLoads()
    {
        var conflict = NewConflict();
        A.CallTo(() => _repository.GetLatest<BaristaOrder>(_command.OrderId)).Returns((BaristaOrder)null);
        A.CallTo(() => _repository.Save(A<BaristaOrder>._)).ThrowsAsync(conflict);

        var thrown = await Should.ThrowAsync<AggregateConflictException>(() => HandleCancel(_repository, _command));

        thrown.ShouldBeSameAs(conflict);
        A.CallTo(() => _repository.GetLatest<BaristaOrder>(_command.OrderId)).MustHaveHappened(3, Times.Exactly);
        A.CallTo(() => _repository.Save(A<BaristaOrder>._)).MustHaveHappened(3, Times.Exactly);
    }

    [Fact]
    public async Task Cancel_DefaultOrderId_ThrowsArgumentException()
    {
        await Should.ThrowAsync<ArgumentException>(() => HandleCancel(_repository, _command with { OrderId = default }));

        Fake.GetCalls(_repository).ShouldBeEmpty();
    }

    [Fact]
    public async Task Cancel_WithoutACancelTime_ThrowsArgumentExceptionBeforeLoading()
    {
        await Should.ThrowAsync<ArgumentException>(() => HandleCancel(_repository, _command with { CanceledAt = default }));

        Fake.GetCalls(_repository).ShouldBeEmpty();
    }

    [Fact]
    public async Task AMalformedCancel_LeavesAKnownTicketOpenAndStartsNoStream()
    {
        var repository = new InMemoryRepository();
        var unknownId = Guid.NewGuid();
        await Place(repository, _command.OrderId);

        await Should.ThrowAsync<ArgumentException>(() => HandleCancel(repository, _command with { CanceledAt = default }));
        await Should.ThrowAsync<ArgumentException>(() => HandleCancel(repository, new CancelOrder(unknownId, default)));

        var known = await repository.GetLatest<BaristaOrder>(_command.OrderId);
        known.IsCanceled.ShouldBeFalse();
        known.IsCompleted.ShouldBeFalse();
        known.GetPendingEvents().ShouldHaveSingleItem().ShouldBeOfType<OrderPlaced>();
        (await repository.GetLatest<BaristaOrder>(unknownId)).ShouldBeNull();
        (await Place(repository, unknownId)).ShouldBeOfType<PlaceOrderResult.Placed>();
    }

    [Theory]
    [InlineData("PX")]
    [InlineData("XP")]
    [InlineData("PXP")]
    [InlineData("XPX")]
    [InlineData("PPXX")]
    [InlineData("XXPP")]
    [InlineData("XPXP")]
    public async Task PlacementAndCancel_InAnyOrderAndRepetition_LeaveTheOrderCanceledAndNeverOpen(string deliveries)
    {
        var repository = new InMemoryRepository();
        var cancelDelivered = false;
        var cancelBeforePlacement = deliveries[0] == 'X';

        foreach (var delivery in deliveries)
        {
            if (delivery == 'P')
            {
                var result = await Place(repository, _command.OrderId);
                if (cancelDelivered)
                {
                    result.ShouldBeOfType<PlaceOrderResult.AlreadyPlaced>();
                }
            }
            else
            {
                var result = await HandleCancel(repository, _command);
                if (cancelBeforePlacement)
                {
                    result.ShouldBe(CancelOrderResult.CanceledBeforePlaced);
                }

                cancelDelivered = true;
            }
        }

        var final = await repository.GetLatest<BaristaOrder>(_command.OrderId);
        final.ShouldNotBeNull();
        final.IsCanceled.ShouldBeTrue();
        final.GetPendingEvents().Count(e => e is OrderCanceled or OrderCanceledBeforePlaced).ShouldBe(1);
    }

    [Fact]
    public async Task Cancel_AlreadyCanceled_ReturnsAlreadyCanceledWithoutSaving()
    {
        var order = NewOrder(_command.OrderId);
        order.Cancel(_command.CanceledAt);
        A.CallTo(() => _repository.GetLatest<BaristaOrder>(_command.OrderId)).Returns(order);

        var result = await HandleCancel(_repository, _command with { CanceledAt = _command.CanceledAt.AddMinutes(1) });

        result.ShouldBe(CancelOrderResult.AlreadyCanceled);
        order.GetPendingEvents().OfType<OrderCanceled>().ShouldHaveSingleItem();
        order.CanceledAt.ShouldBe(_command.CanceledAt);
        A.CallTo(() => _repository.Save(A<BaristaOrder>._)).MustNotHaveHappened();
    }

    private AggregateConflictException NewConflict() => new(typeof(BaristaOrder), _command.OrderId);

    private static Task<CancelOrderResult> HandleCancel(IRepository repository, CancelOrder command) =>
        new CancelOrderHandler(repository, NullLogger<CancelOrderHandler>.Instance).Handle(command, CancellationToken.None);

    private static Task<PlaceOrderResult> Place(IRepository repository, Guid id) =>
        new PlaceOrderHandler(repository, NullLogger<PlaceOrderHandler>.Instance)
            .Handle(new PlaceOrder(id, [new(Guid.NewGuid(), "Latte", 1, 4)], "John Doe"), CancellationToken.None);

    private static BaristaOrder NewOrder(Guid id) => new(id, [new(Guid.NewGuid(), "Latte", 1, 4)], "John Doe");
}
