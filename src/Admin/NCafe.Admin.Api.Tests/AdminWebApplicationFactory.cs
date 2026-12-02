using FakeItEasy;
using KurrentDB.Client;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using NCafe.Admin.Domain.ReadModels;
using NCafe.Core.Projections;
using NCafe.Core.ReadModels;
using NCafe.Core.Repositories;
using NCafe.Infrastructure.EventStore;
using RabbitMQ.Client;

namespace NCafe.Admin.Api.Tests;

public class AdminWebApplicationFactory<TProgram> : WebApplicationFactory<TProgram> where TProgram : class
{
    public IRepository FakeRepository { get; } = A.Fake<IRepository>();
    public IReadModelRepository<Product> FakeReadModelRepository { get; } = A.Fake<IReadModelRepository<Product>>();

    // Runs inside WebApplication.CreateBuilder, before Program.cs reads these flags. ConfigureAppConfiguration in
    // ConfigureWebHost is applied after registration and would leave the relay registered.
    protected override void ConfigureWebApplicationBuilder(IHostApplicationBuilder builder) =>
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["EventStore:EnableProjections"] = "false",
            ["EventStore:EnableOutboxRelay"] = "false",
        });

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Tests");

        builder.ConfigureServices(services =>
        {
            services.RemoveAll<IRepository>();
            services.AddSingleton(FakeRepository);
            services.RemoveAll<IReadModelRepository<Product>>();
            services.AddSingleton(FakeReadModelRepository);
            services.RemoveAll<IProjectionService<Product>>();
            services.AddSingleton(A.Fake<IProjectionService<Product>>());
            services.RemoveAll<IConnection>();
            services.AddSingleton(A.Fake<IConnection>());
        });

        // ConfigureTestServices runs after Program.cs has registered its services and before the host starts. A registered
        // relay fails the test here, before it could create or consume a group on the developer's KurrentDB.
        builder.ConfigureTestServices(services =>
        {
            if (services.Any(d => d.ImplementationType == typeof(EventStoreOutboxRelay)
                               || d.ServiceType == typeof(KurrentDBPersistentSubscriptionsClient)))
            {
                throw new InvalidOperationException(
                    "The test host registered the outbox relay. Set EventStore:EnableOutboxRelay to false in ConfigureWebApplicationBuilder.");
            }
        });
    }
}
