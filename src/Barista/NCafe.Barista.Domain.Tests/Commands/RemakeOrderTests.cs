using Microsoft.Extensions.Logging.Abstractions;
using NCafe.Barista.Domain.Commands;
using NCafe.Barista.Domain.Entities;
using NCafe.Barista.Domain.Events;
using NCafe.Barista.Domain.Exceptions;
using NCafe.Core.Exceptions;
using NCafe.Core.Repositories;
using System.Threading;

namespace NCafe.Barista.Domain.Tests.Commands;

public class RemakeOrderTests
{
    private readonly RemakeOrder _command = new(Guid.NewGuid(), 1, DateTimeOffset.Parse("2026-12-03T10:10:00+00:00"));

    [Fact]
    public async Task Remake_CompletedOrder_SavesTheRemakeAndReturnsTheReopenedTicket()
    {
        var repository = new InMemoryRepository();
        await SaveCompleted(repository);

        var result = await HandleRemake(repository, _command);

        var stored = await repository.GetLatest<BaristaOrder>(_command.OrderId);
        var remade = stored.GetPendingEvents().OfType<OrderRemakeRequested>().ShouldHaveSingleItem();
        stored.GetPendingEvents().Last().ShouldBeSameAs(remade);
        remade.Remake.ShouldBe(1);
        remade.RequestedAt.ShouldBe(_command.RequestedAt);
        var ticket = result.ShouldBeOfType<RemakeOrderResult.Reopened>().Ticket;
        ticket.ShouldBe(stored.ToTicket(2));
        ticket.Remake.ShouldBe(1);
        ticket.PreparationStartedAt.ShouldBeNull();
        remade.Version.ShouldBe(2);
    }

    [Fact]
    public async Task Remake_RedeliveredWhileUntouched_ReturnsTheSameTicketWithoutSaving()
    {
        var repository = new InMemoryRepository();
        var order = await SaveCompleted(repository);
        var first = await HandleRemake(repository, _command);
        var eventsAfterFirst = order.GetPendingEvents().Count;

        var second = await HandleRemake(repository, _command);

        second.ShouldBeOfType<RemakeOrderResult.Reopened>();
        second.ShouldBe(first);
        order.GetPendingEvents().Count.ShouldBe(eventsAfterFirst);
    }

    [Fact]
    public async Task Remake_RedeliveredAfterTheTicketWasStarted_AnnouncesTheStartedTicketWithoutSaving()
    {
        var repository = new InMemoryRepository();
        var order = await SaveCompleted(repository);
        await HandleRemake(repository, _command);
        order.StartPreparation();
        var eventsAfterStart = order.GetPendingEvents().Count;

        var deliveryRepository = A.Fake<IRepository>(options => options.Wrapping(repository));
        var result = await HandleRemake(deliveryRepository, _command);

        var ticket = result.ShouldBeOfType<RemakeOrderResult.Reopened>().Ticket;
        ticket.ShouldBe(order.ToTicket(3));
        ticket.PreparationStartedAt.ShouldNotBeNull().ShouldBe(order.PreparationStartedAt.Value);
        order.GetPendingEvents().Count.ShouldBe(eventsAfterStart);
        A.CallTo(() => deliveryRepository.Save(A<BaristaOrder>._)).MustNotHaveHappened();
    }

    [Theory]
    [InlineData(false, 3)]
    [InlineData(true, 4)]
    public async Task Remake_SupersededDeliveryWhileALaterRemakeIsOpen_AnnouncesTheLaterTicketWithoutSaving(bool started, int revision)
    {
        var repository = new InMemoryRepository();
        var order = new BaristaOrder(_command.OrderId, [new(Guid.NewGuid(), "Latte", 1, 4)], "John Doe");
        order.StartPreparation();
        order.CompletePreparation();
        await repository.Save(order);
        await HandleRemake(repository, _command with { Remake = 2 });
        if (started)
        {
            order.StartPreparation();
            await repository.Save(order);
        }

        var deliveryRepository = A.Fake<IRepository>(options => options.Wrapping(repository));
        var result = await HandleRemake(deliveryRepository, _command);

        var ticket = result.ShouldBeOfType<RemakeOrderResult.Reopened>().Ticket;
        ticket.ShouldBe(order.ToTicket(revision));
        ticket.Remake.ShouldBe(2);
        ticket.PreparationStartedAt.ShouldBe(order.PreparationStartedAt);
        (ticket.PreparationStartedAt is not null).ShouldBe(started);
        order.GetPendingEvents().Count.ShouldBe(revision + 1);
        order.GetPendingEvents().OfType<OrderRemakeRequested>().ShouldHaveSingleItem().Remake.ShouldBe(2);
        A.CallTo(() => deliveryRepository.Save(A<BaristaOrder>._)).MustNotHaveHappened();
    }

    [Fact]
    public async Task Remake_RedeliveredAfterTheRemakeWasCompleted_IsIgnored()
    {
        var repository = new InMemoryRepository();
        var order = await SaveCompleted(repository);
        await HandleRemake(repository, _command);
        order.StartPreparation();
        order.CompletePreparation();
        await repository.Save(order);
        var eventsAfterComplete = order.GetPendingEvents().ToArray();

        var deliveryRepository = A.Fake<IRepository>(options => options.Wrapping(repository));
        var result = await HandleRemake(deliveryRepository, _command);

        result.ShouldBeOfType<RemakeOrderResult.Ignored>();
        order.GetPendingEvents().ShouldBe(eventsAfterComplete);
        A.CallTo(() => deliveryRepository.Save(A<BaristaOrder>._)).MustNotHaveHappened();
    }

    [Fact]
    public async Task Remake_UnknownOrder_ThrowsOrderNotFound()
    {
        var repository = A.Fake<IRepository>();
        A.CallTo(() => repository.GetLatest<BaristaOrder>(_command.OrderId)).Returns((BaristaOrder)null);

        var exception = await Should.ThrowAsync<OrderNotFoundException>(() => HandleRemake(repository, _command));

        exception.OrderId.ShouldBe(_command.OrderId);
        A.CallTo(() => repository.Save(A<BaristaOrder>._)).MustNotHaveHappened();
    }

    [Fact]
    public async Task Remake_WhenACancelLandsFirst_ReloadsAndIsIgnored()
    {
        var repository = A.Fake<IRepository>();
        var completed = Completed(_command.OrderId);
        var canceled = Completed(_command.OrderId);
        canceled.Cancel(DateTimeOffset.UnixEpoch);
        A.CallTo(() => repository.GetLatest<BaristaOrder>(_command.OrderId)).ReturnsNextFromSequence(completed, canceled);
        A.CallTo(() => repository.Save(completed)).ThrowsAsync(new AggregateConflictException(typeof(BaristaOrder), _command.OrderId));

        var result = await HandleRemake(repository, _command);

        result.ShouldBeOfType<RemakeOrderResult.Ignored>();
        A.CallTo(() => repository.GetLatest<BaristaOrder>(_command.OrderId)).MustHaveHappenedTwiceExactly();
        A.CallTo(() => repository.Save(canceled)).MustNotHaveHappened();
        canceled.GetPendingEvents().OfType<OrderRemakeRequested>().ShouldBeEmpty();
    }

    // B3: a cancel is final over any remake, whichever queue Barista happens to drain first and however often.
    [Theory]
    [InlineData("RX")]
    [InlineData("XR")]
    [InlineData("RXR")]
    [InlineData("XRX")]
    [InlineData("RRXX")]
    [InlineData("XXRR")]
    public async Task RemakeAndCancel_InAnyOrderAndRepetition_EndCanceledAndNeverReopened(string deliveries)
    {
        var repository = new InMemoryRepository();
        await SaveCompleted(repository);
        var cancel = new CancelOrder(_command.OrderId, DateTimeOffset.Parse("2026-12-03T10:11:00+00:00"));
        var cancelDelivered = false;

        foreach (var delivery in deliveries)
        {
            if (delivery == 'R')
            {
                var result = await HandleRemake(repository, _command);
                if (cancelDelivered)
                {
                    result.ShouldBeOfType<RemakeOrderResult.Ignored>();
                }
            }
            else
            {
                await new CancelOrderHandler(repository, NullLogger<CancelOrderHandler>.Instance).Handle(cancel, CancellationToken.None);
                cancelDelivered = true;
            }
        }

        var final = await repository.GetLatest<BaristaOrder>(_command.OrderId);
        final.IsCanceled.ShouldBeTrue();
        final.IsOpen.ShouldBeFalse();
        var events = final.GetPendingEvents();
        events.OfType<OrderCanceled>().ShouldHaveSingleItem();
        events.OfType<OrderRemakeRequested>().Count().ShouldBeLessThanOrEqualTo(1);
        // Nothing is appended once the cancel is recorded.
        events.Last().ShouldBeOfType<OrderCanceled>();
    }

    private async Task<BaristaOrder> SaveCompleted(InMemoryRepository repository)
    {
        var order = Completed(_command.OrderId);
        await repository.Save(order);
        return order;
    }

    private static BaristaOrder Completed(Guid id)
    {
        var order = new BaristaOrder(id, [new(Guid.NewGuid(), "Latte", 1, 4)], "John Doe");
        order.CompletePreparation();
        return order;
    }

    private static Task<RemakeOrderResult> HandleRemake(IRepository repository, RemakeOrder command) =>
        new RemakeOrderHandler(repository, NullLogger<RemakeOrderHandler>.Instance).Handle(command, CancellationToken.None);
}
