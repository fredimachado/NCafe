using FakeItEasy;
using NCafe.Barista.Worker.Projections;
using NCafe.Barista.Domain.Events;
using NCafe.Barista.Domain.ReadModels;
using NCafe.Core.Projections;
using Shouldly;

namespace NCafe.Barista.Worker.Tests.Projections;

public class BaristaOrderProjectionServiceTests
{
    // A projection without a handler for an event never advances the read model's version, so after a Start every
    // reload would carry a stale version and Complete would answer 409 forever.
    [Fact]
    public void OrderPreparationStarted_SetsPreparationStartedAt()
    {
        var projections = A.Fake<IProjectionService<BaristaOrder>>();
        var updates = new List<(GetModelId<OrderPreparationStarted> GetId, ModelUpdate<OrderPreparationStarted, BaristaOrder> Update)>();
        A.CallTo(() => projections.OnUpdate(A<GetModelId<OrderPreparationStarted>>._, A<ModelUpdate<OrderPreparationStarted, BaristaOrder>>._))
            .Invokes((GetModelId<OrderPreparationStarted> getId, ModelUpdate<OrderPreparationStarted, BaristaOrder> update) =>
                updates.Add((getId, update)));
        using var service = new BaristaOrderProjectionService(projections);
        var id = Guid.NewGuid();
        var started = new OrderPreparationStarted(id, 0) { PreparationStartedAt = DateTimeOffset.Parse("2026-12-03T10:00:00+00:00") };
        var model = new BaristaOrder { Id = id, CustomerName = "Ana", Items = [] };

        var (getId, update) = updates.ShouldHaveSingleItem();
        update(started, model);

        getId(started).ShouldBe(id);
        model.PreparationStartedAt.ShouldBe(started.PreparationStartedAt);
    }

    [Fact]
    public void OrderCanceled_MarksTheOrderCanceled()
    {
        var projections = A.Fake<IProjectionService<BaristaOrder>>();
        var updates = new List<(GetModelId<OrderCanceled> GetId, ModelUpdate<OrderCanceled, BaristaOrder> Update)>();
        A.CallTo(() => projections.OnUpdate(A<GetModelId<OrderCanceled>>._, A<ModelUpdate<OrderCanceled, BaristaOrder>>._))
            .Invokes((GetModelId<OrderCanceled> getId, ModelUpdate<OrderCanceled, BaristaOrder> update) =>
                updates.Add((getId, update)));
        using var service = new BaristaOrderProjectionService(projections);
        var id = Guid.NewGuid();
        var canceled = new OrderCanceled(id, DateTimeOffset.UnixEpoch);
        var model = new BaristaOrder { Id = id, CustomerName = "Ana", Items = [] };

        var (getId, update) = updates.ShouldHaveSingleItem();
        update(canceled, model);

        getId(canceled).ShouldBe(id);
        model.IsCanceled.ShouldBeTrue();
        model.CanceledAt.ShouldBe(canceled.CanceledAt);
    }

    [Fact]
    public void OrderRemakeRequested_ReopensTheTicket()
    {
        var projections = A.Fake<IProjectionService<BaristaOrder>>();
        var updates = new List<(GetModelId<OrderRemakeRequested> GetId, ModelUpdate<OrderRemakeRequested, BaristaOrder> Update)>();
        A.CallTo(() => projections.OnUpdate(A<GetModelId<OrderRemakeRequested>>._, A<ModelUpdate<OrderRemakeRequested, BaristaOrder>>._))
            .Invokes((GetModelId<OrderRemakeRequested> getId, ModelUpdate<OrderRemakeRequested, BaristaOrder> update) =>
                updates.Add((getId, update)));
        using var service = new BaristaOrderProjectionService(projections);
        var id = Guid.NewGuid();
        var remade = new OrderRemakeRequested(id, 2, DateTimeOffset.Parse("2026-12-03T10:10:00+00:00"));
        var model = new BaristaOrder
        {
            Id = id, CustomerName = "Ana", Items = [], Remake = 1, IsCompleted = true,
            PreparationStartedAt = DateTimeOffset.Parse("2026-12-03T10:00:00+00:00"),
            OrderPreparedAt = DateTimeOffset.Parse("2026-12-03T10:05:00+00:00"),
        };

        var (getId, update) = updates.ShouldHaveSingleItem();
        update(remade, model);

        getId(remade).ShouldBe(id);
        model.IsCompleted.ShouldBeFalse();
        model.PreparationStartedAt.ShouldBeNull();
        model.OrderPreparedAt.ShouldBeNull();
        model.Remake.ShouldBe(2);
    }

    [Fact]
    public void OrderCanceledBeforePlaced_HasNoHandler()
    {
        var projections = A.Fake<IProjectionService<BaristaOrder>>();

        using var service = new BaristaOrderProjectionService(projections);

        A.CallTo(() => projections.OnCreate(A<Func<OrderCanceledBeforePlaced, BaristaOrder>>._)).MustNotHaveHappened();
        A.CallTo(() => projections.OnUpdate(A<GetModelId<OrderCanceledBeforePlaced>>._,
            A<ModelUpdate<OrderCanceledBeforePlaced, BaristaOrder>>._)).MustNotHaveHappened();
    }
}
