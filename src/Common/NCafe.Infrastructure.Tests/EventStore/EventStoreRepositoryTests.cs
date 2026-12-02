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

    [Fact]
    public Task GetById_MissingStream_ReturnsNull() => WithRepository(async repository =>
    {
        var aggregate = await repository.GetById<TestAggregate>(Guid.NewGuid());

        aggregate.ShouldBeNull();
    });

    [Fact]
    public Task GetById_SavedAggregate_LoadsIt() => WithRepository(async repository =>
    {
        var id = Guid.NewGuid();
        await repository.Save(new TestAggregate(id));

        var aggregate = await repository.GetById<TestAggregate>(id);

        aggregate.ShouldNotBeNull();
        aggregate.Id.ShouldBe(id);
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

        private void Apply(TestEvent @event) => Id = @event.Id;
    }

    private sealed record TestEvent : Event;
}
