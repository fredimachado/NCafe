using FakeItEasy;
using KurrentDB.Client;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.StackExchangeRedis;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NCafe.Barista.Domain.ReadModels;
using NCafe.Core.Projections;
using NCafe.Core.ReadModels;
using NCafe.Core.Repositories;
using NCafe.Infrastructure.EventStore;
using RabbitMQ.Client;

namespace NCafe.Barista.Api.Tests;

public class BaristaWebApplicationFactory<TProgram> : WebApplicationFactory<TProgram> where TProgram : class
{
    public IRepository FakeRepository { get; } = A.Fake<IRepository>();
    public IReadModelRepository<BaristaOrder> FakeReadModelRepository { get; } = A.Fake<IReadModelRepository<BaristaOrder>>();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Tests");

        builder.ConfigureServices(services =>
        {
            services.RemoveAll<IRepository>();
            services.AddSingleton(FakeRepository);
            services.RemoveAll<IReadModelRepository<BaristaOrder>>();
            services.AddSingleton(FakeReadModelRepository);
            services.RemoveAll<IConnection>();
            services.AddSingleton(A.Fake<IConnection>());
        });

        // Reject these registrations before the host can start a projector or relay against the developer's services.
        builder.ConfigureTestServices(services =>
        {
            if (services.Any(d => d.ImplementationType == typeof(EventStoreOutboxRelay)
                               || d.ServiceType == typeof(KurrentDBPersistentSubscriptionsClient)
                               || d.ServiceType.IsGenericType && d.ServiceType.GetGenericTypeDefinition() == typeof(IProjectionService<>)))
            {
                throw new InvalidOperationException(
                    "The API registered a projection or the outbox relay; they run in the worker (see https://fredimachado.github.io/NCafe/services/workers).");
            }

            if (!services.Any(d => d.ServiceType == typeof(HubLifetimeManager<>)
                                && d.ImplementationType == typeof(RedisHubLifetimeManager<>)))
            {
                throw new InvalidOperationException("Program.cs registered no Redis backplane for SignalR.");
            }

            // Keep hub broadcasts in process so tests never connect to the developer's Redis for SignalR.
            services.RemoveAll(typeof(HubLifetimeManager<>));
            services.AddSingleton(typeof(HubLifetimeManager<>), typeof(DefaultHubLifetimeManager<>));
        });
    }
}
