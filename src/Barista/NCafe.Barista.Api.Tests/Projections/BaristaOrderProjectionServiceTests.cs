using FakeItEasy;
using NCafe.Barista.Api.Projections;
using NCafe.Barista.Domain.Events;
using NCafe.Barista.Domain.ReadModels;
using NCafe.Core.Projections;
using Shouldly;

namespace NCafe.Barista.Api.Tests.Projections;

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
        var started = new OrderPreparationStarted(id) { PreparationStartedAt = DateTimeOffset.Parse("2026-12-03T10:00:00+00:00") };
        var model = new BaristaOrder { Id = id, CustomerName = "Ana", Items = [] };

        var (getId, update) = updates.ShouldHaveSingleItem();
        update(started, model);

        getId(started).ShouldBe(id);
        model.PreparationStartedAt.ShouldBe(started.PreparationStartedAt);
    }
}
