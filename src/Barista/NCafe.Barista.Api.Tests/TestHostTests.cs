using KurrentDB.Client;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using NCafe.Barista.Api.Hubs;
using NCafe.Infrastructure.EventStore;
using Shouldly;

namespace NCafe.Barista.Api.Tests;

public class TestHostTests(BaristaWebApplicationFactory<Program> factory) : IClassFixture<BaristaWebApplicationFactory<Program>>
{
    [Fact]
    public void TestHost_RegistersNoOutboxRelay()
    {
        factory.Services.GetServices<IHostedService>().OfType<EventStoreOutboxRelay>().ShouldBeEmpty();
        factory.Services.GetService<KurrentDBPersistentSubscriptionsClient>().ShouldBeNull();
    }

    [Fact]
    public void TestHost_RefusesARegisteredRelay()
    {
        using var relayEnabled = new RelayEnabledFactory();

        var exception = Should.Throw<Exception>(() => relayEnabled.Services);

        Causes(exception).OfType<InvalidOperationException>()
            .ShouldContain(e => e.Message.StartsWith("The test host registered the outbox relay."));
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

    // The guard throws while the host's services are built, before any hosted service starts, so no relay runs.
    private sealed class RelayEnabledFactory : BaristaWebApplicationFactory<Program>
    {
        protected override void ConfigureWebApplicationBuilder(IHostApplicationBuilder builder)
        {
            base.ConfigureWebApplicationBuilder(builder);
            // Added after the base flags, so this source wins and Program.cs registers the relay.
            builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["EventStore:EnableOutboxRelay"] = "true",
            });
        }
    }
}
