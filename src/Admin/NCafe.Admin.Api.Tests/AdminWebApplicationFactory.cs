using FakeItEasy;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NCafe.Admin.Domain.ReadModels;
using NCafe.Core.Projections;
using NCafe.Core.ReadModels;
using NCafe.Core.Repositories;

namespace NCafe.Admin.Api.Tests;

public class AdminWebApplicationFactory<TProgram> : WebApplicationFactory<TProgram> where TProgram : class
{
    public IRepository FakeRepository { get; } = A.Fake<IRepository>();
    public IReadModelRepository<Product> FakeReadModelRepository { get; } = A.Fake<IReadModelRepository<Product>>();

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
            services.RemoveAll<IReadModelRepository<Product>>();
            services.AddSingleton(FakeReadModelRepository);
            services.RemoveAll<IProjectionService<Product>>();
            services.AddSingleton(A.Fake<IProjectionService<Product>>());
        });
    }
}
