using KurrentDB.Client;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using NCafe.Core.Domain;
using NCafe.Core.Exceptions;
using NCafe.Core.Repositories;
using NCafe.Infrastructure.Tests.Fixtures;
using Shouldly;

namespace NCafe.Infrastructure.Tests.EventStore;

public sealed class EventStoreRepositoryTests(KurrentDbFixture eventStore) : IClassFixture<KurrentDbFixture>
{
    [Fact]
    public Task SavingNewAggregateTwice_ThrowsAggregateConflictException() => WithRepository(async repository =>
    {
        var id = Guid.NewGuid();

        await repository.Save(new TestAggregate(id));

        var conflict = await Should.ThrowAsync<AggregateConflictException>(() => repository.Save(new TestAggregate(id)));
        conflict.AggregateType.ShouldBe(typeof(TestAggregate));
        conflict.AggregateId.ShouldBe(id);
        conflict.InnerException.ShouldBeOfType<WrongExpectedVersionException>();
    });

    [Theory]
    [InlineData(0)]
    [InlineData(5)]
    public Task GetById_MissingStream_ReturnsNull(long version) => WithRepository(async repository =>
    {
        var aggregate = await repository.GetById<TestAggregate>(Guid.NewGuid(), version);

        aggregate.ShouldBeNull();
    });

    [Fact]
    public Task GetById_AtExpectedVersion_LoadsIt() => WithRepository(async repository =>
    {
        var id = Guid.NewGuid();
        await repository.Save(new TestAggregate(id));

        var aggregate = await repository.GetById<TestAggregate>(id, 0);

        aggregate.ShouldNotBeNull();
        aggregate.Id.ShouldBe(id);
    });

    [Fact]
    public Task GetById_AtOtherVersion_ThrowsAggregateConflict() => WithRepository(async repository =>
    {
        var id = Guid.NewGuid();
        await repository.Save(new TestAggregate(id));
        var aggregate = (await repository.GetById<TestAggregate>(id, 0)).ShouldNotBeNull();
        aggregate.Touch();
        await repository.Save(aggregate);

        var conflict = await Should.ThrowAsync<AggregateConflictException>(() => repository.GetById<TestAggregate>(id, 0));
        conflict.AggregateType.ShouldBe(typeof(TestAggregate));
        conflict.AggregateId.ShouldBe(id);
    });

    [Fact]
    public Task Save_ReturnsTheStreamRevisionAfterTheAppend() => WithRepository(async repository =>
    {
        var id = Guid.NewGuid();

        (await repository.Save(new TestAggregate(id))).ShouldBe(0);

        var aggregate = (await repository.GetById<TestAggregate>(id, 0)).ShouldNotBeNull();
        aggregate.Touch();
        (await repository.Save(aggregate)).ShouldBe(1);
    });

    [Fact]
    public Task SaveAfterAnotherScreenSaved_ThrowsAggregateConflict() => WithRepository(async repository =>
    {
        var id = Guid.NewGuid();
        await repository.Save(new TestAggregate(id));
        var first = (await repository.GetById<TestAggregate>(id, 0)).ShouldNotBeNull();
        var second = (await repository.GetById<TestAggregate>(id, 0)).ShouldNotBeNull();
        first.Touch();
        second.Touch();

        await repository.Save(first);

        var conflict = await Should.ThrowAsync<AggregateConflictException>(() => repository.Save(second));
        conflict.AggregateId.ShouldBe(id);
    });

    [Fact]
    public Task GetLatest_MissingStream_ReturnsNull() => WithRepository(async repository =>
    {
        var aggregate = await repository.GetLatest<TestAggregate>(Guid.NewGuid());

        aggregate.ShouldBeNull();
    });

    [Fact]
    public Task GetLatest_LoadsTheCurrentRevision() => WithRepository(async repository =>
    {
        var id = Guid.NewGuid();
        await repository.Save(new TestAggregate(id));
        var touched = (await repository.GetById<TestAggregate>(id, 0)).ShouldNotBeNull();
        touched.Touch();
        await repository.Save(touched);

        var aggregate = (await repository.GetLatest<TestAggregate>(id)).ShouldNotBeNull();

        aggregate.Id.ShouldBe(id);
        aggregate.Touch();
        (await repository.Save(aggregate)).ShouldBe(2);
    });

    [Fact]
    public Task SaveAfterGetLatest_WhenAnotherWriterAppended_ThrowsAggregateConflict() => WithRepository(async repository =>
    {
        var id = Guid.NewGuid();
        await repository.Save(new TestAggregate(id));
        var first = (await repository.GetLatest<TestAggregate>(id)).ShouldNotBeNull();
        var second = (await repository.GetLatest<TestAggregate>(id)).ShouldNotBeNull();
        first.Touch();
        second.Touch();

        await repository.Save(first);

        var conflict = await Should.ThrowAsync<AggregateConflictException>(() => repository.Save(second));
        conflict.AggregateId.ShouldBe(id);
    });

    private async Task WithRepository(Func<IRepository, Task> test)
    {
        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
        builder.Configuration["ConnectionStrings:eventstore"] = eventStore.ConnectionString;
        builder.AddEventStore("eventstore");
        using var host = builder.Build();
        await test(host.Services.GetRequiredService<IRepository>());
    }

    private sealed class TestAggregate : AggregateRoot
    {
        private TestAggregate()
        {
        }

        public TestAggregate(Guid id) => RaiseEvent(new TestEvent { Id = id });

        public void Touch() => RaiseEvent(new TestTouched { Id = Id });

        private void Apply(TestEvent @event) => Id = @event.Id;

        private void Apply(TestTouched @event)
        {
        }
    }

    private sealed record TestEvent : Event;

    private sealed record TestTouched : Event;
}
