using FakeItEasy;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NCafe.Barista.Domain.ReadModels;
using NCafe.Core.Projections;
using NCafe.Core.ReadModels;
using NCafe.Core.Repositories;
using RabbitMQ.Client;

namespace NCafe.Barista.Api.Tests;

public class BaristaWebApplicationFactory<TProgram> : WebApplicationFactory<TProgram> where TProgram : class
{
    public IRepository FakeRepository { get; } = A.Fake<IRepository>();
    public IReadModelRepository<BaristaOrder> FakeReadModelRepository { get; } = A.Fake<IReadModelRepository<BaristaOrder>>();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Tests");
        builder.ConfigureAppConfiguration((_, configuration) =>
            configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["EventStore:EnableProjections"] = "false",
            }));

        builder.ConfigureServices(services =>
        {
            services.RemoveAll<IRepository>();
            services.AddSingleton(FakeRepository);
            services.RemoveAll<IReadModelRepository<BaristaOrder>>();
            services.AddSingleton(FakeReadModelRepository);
            services.RemoveAll<IProjectionService<BaristaOrder>>();
            services.AddSingleton(A.Fake<IProjectionService<BaristaOrder>>());
            services.RemoveAll<IConnection>();
            services.AddSingleton(A.Fake<IConnection>());
        });
    }
}
