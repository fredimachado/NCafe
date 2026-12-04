using FakeItEasy;
using KurrentDB.Client;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NCafe.Admin.Domain.ReadModels;
using NCafe.Core.Projections;
using NCafe.Core.ReadModels;
using NCafe.Core.Repositories;
using NCafe.Infrastructure.EventStore;

namespace NCafe.Admin.Api.Tests;

public class AdminWebApplicationFactory<TProgram> : WebApplicationFactory<TProgram> where TProgram : class
{
    public IRepository FakeRepository { get; } = A.Fake<IRepository>();
    public IReadModelRepository<Product> FakeReadModelRepository { get; } = A.Fake<IReadModelRepository<Product>>();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Tests");

        builder.ConfigureServices(services =>
        {
            services.RemoveAll<IRepository>();
            services.AddSingleton(FakeRepository);
            services.RemoveAll<IReadModelRepository<Product>>();
            services.AddSingleton(FakeReadModelRepository);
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
        });
    }
}
