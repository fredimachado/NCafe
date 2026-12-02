using DotNet.Testcontainers.Builders;
using KurrentDB.Client;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using NCafe.Core.Domain;
using NCafe.Core.Exceptions;
using NCafe.Core.Repositories;
using Shouldly;
using System.Net;

namespace NCafe.Infrastructure.Tests.EventStore;

public sealed class EventStoreRepositoryTests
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

    private static async Task WithRepository(Func<IRepository, Task> test)
    {
        const int port = 2113;
        await using var container = new ContainerBuilder("docker.kurrent.io/kurrent-latest/kurrentdb:26.1.1")
            .WithEnvironment("KURRENTDB_INSECURE", "true")
            .WithEnvironment("KURRENTDB_RUN_PROJECTIONS", "All")
            .WithPortBinding(port, assignRandomHostPort: true)
            .WithWaitStrategy(Wait.ForUnixContainer()
                .UntilHttpRequestIsSucceeded(request => request.ForPort(port).ForPath("/health/live")
                    .ForStatusCode(HttpStatusCode.NoContent)))
            .Build();
        await container.StartAsync();

        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());
        builder.Configuration["ConnectionStrings:eventstore"] =
            $"esdb://{container.Hostname}:{container.GetMappedPublicPort(port)}?tls=false";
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
