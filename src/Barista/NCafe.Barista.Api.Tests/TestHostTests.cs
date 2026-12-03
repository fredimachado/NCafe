using FakeItEasy;
using KurrentDB.Client;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using NCafe.Barista.Api.Hubs;
using NCafe.Barista.Domain.ReadModels;
using NCafe.Contracts;
using NCafe.Core.Projections;
using NCafe.Core.ReadModels;
using NCafe.Infrastructure.EventStore;
using NCafe.Infrastructure.ReadModels;
using Shouldly;

namespace NCafe.Barista.Api.Tests;

public class TestHostTests(BaristaWebApplicationFactory<Program> factory) : IClassFixture<BaristaWebApplicationFactory<Program>>
{
    [Fact]
    public void TestHost_RunsNoProjectionOrRelay()
    {
        var registrations = factory.Services.GetRequiredService<IServiceProviderIsService>();
        registrations.IsService(typeof(IProjectionService<BaristaOrder>)).ShouldBeFalse();
        registrations.IsService(typeof(IReadModelWriter<BaristaOrder>)).ShouldBeFalse();
        factory.Services.GetServices<IHostedService>().OfType<EventStoreOutboxRelay>().ShouldBeEmpty();
        registrations.IsService(typeof(KurrentDBPersistentSubscriptionsClient)).ShouldBeFalse();
    }

    [Fact]
    public void TestHost_ReadsTheKeyPrefixItsWorkerWrites()
    {
        var apiPrefix = factory.Services.GetRequiredService<IOptions<ReadModelSettings>>().Value.KeyPrefix;
        apiPrefix.ShouldBe(RepositoryFiles.WorkerSettings("Barista")["ReadModels:KeyPrefix"]);
    }

    [Theory]
    [InlineData("projection")]
    [InlineData("relay")]
    public void TestHost_RefusesAProjectionOrRelay(string injected)
    {
        using var withRegistration = new InjectedRegistrationFactory(injected);

        var exception = Should.Throw<Exception>(() => withRegistration.Services);

        Causes(exception).OfType<InvalidOperationException>()
            .ShouldContain(e => e.Message.StartsWith("The API registered a projection or the outbox relay"));
    }

    [Fact]
    public void TestHost_ReplacesProgramsRedisBackplane()
    {
        factory.Services.GetRequiredService<HubLifetimeManager<OrderHub>>()
            .ShouldBeOfType<DefaultHubLifetimeManager<OrderHub>>();
    }

    private static IEnumerable<Exception> Causes(Exception exception)
    {
        for (var cause = exception; cause is not null; cause = cause.InnerException)
        {
            yield return cause;
        }
    }

    private sealed class InjectedRegistrationFactory(string injected) : BaristaWebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.ConfigureServices(services =>
            {
                if (injected == "projection")
                {
                    services.AddSingleton(A.Fake<IProjectionService<BaristaOrder>>());
                }
                else
                {
                    services.AddHostedService<EventStoreOutboxRelay>();
                }
            });
            base.ConfigureWebHost(builder);
        }
    }
}
