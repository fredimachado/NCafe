using FakeItEasy;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using NCafe.Cashier.Domain.ReadModels;
using NCafe.Core.Projections;
using NCafe.Core.ReadModels;
using NCafe.Core.Repositories;
using RabbitMQ.Client;

namespace NCafe.Cashier.Api.Tests;

public class CashierWebApplicationFactory<TProgram>
    : WebApplicationFactory<TProgram> where TProgram : class
{
    private readonly IRepository _repository;
    private readonly IReadModelRepository<Product> _productRepository;
    private readonly IProjectionService<Product> _productProjectionService;

    public IRepository FakeRepository => _repository;
    public IReadModelRepository<Product> FakeProductRepository => _productRepository;

    // Any call to any member throws, so a broker call anywhere in a request fails that request.
    public IConnection UnreachableBroker { get; } = A.Fake<IConnection>(options => options.Strict());

    public CashierWebApplicationFactory()
    {
        _repository = A.Fake<IRepository>();
        _productRepository = A.Fake<IReadModelRepository<Product>>();
        _productProjectionService = A.Fake<IProjectionService<Product>>();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        Environment.SetEnvironmentVariable("EventStore__EnableProjections", "false");
        Environment.SetEnvironmentVariable("EventStore__EnableOutboxRelay", "false");

        builder.ConfigureServices(services =>
        {
            var repositoryDescriptor = services.SingleOrDefault(
                d => d.ServiceType == typeof(IRepository));
            services.Remove(repositoryDescriptor!);

            var connectionDescriptor = services.SingleOrDefault(
                d => d.ServiceType == typeof(IConnection));
            services.Remove(connectionDescriptor!);

            var productProjectionServiceDescriptor = services.SingleOrDefault(
                d => d.ServiceType == typeof(IProjectionService<Product>));
            services.Remove(productProjectionServiceDescriptor!);

            services.AddSingleton(_repository);
            services.AddSingleton(_productRepository);
            services.AddSingleton(_productProjectionService);
            // Registered as an instance, so the container never calls Dispose on the strict fake.
            services.AddSingleton(UnreachableBroker);
        });

        builder.UseEnvironment("Tests");
    }
}
