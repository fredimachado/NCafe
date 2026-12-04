using FakeItEasy;
using KurrentDB.Client;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using NCafe.Cashier.Api.Payments;
using NCafe.Cashier.Domain.Payments;
using NCafe.Cashier.Domain.ReadModels;
using NCafe.Core.Projections;
using NCafe.Core.ReadModels;
using NCafe.Core.Repositories;
using NCafe.Infrastructure.EventStore;
using NCafe.Infrastructure.MessageBrokers.RabbitMQ;
using RabbitMQ.Client;

namespace NCafe.Cashier.Api.Tests;

public class CashierWebApplicationFactory<TProgram>
    : WebApplicationFactory<TProgram> where TProgram : class
{
    private readonly IRepository _repository;
    private readonly IReadModelRepository<Product> _productRepository;

    public IRepository FakeRepository => _repository;
    public IReadModelRepository<Product> FakeProductRepository => _productRepository;
    public IReadModelWriter<Product> FakeProductWriter { get; } = A.Fake<IReadModelWriter<Product>>();
    public IReadModelRepository<Order> FakeOrderRepository { get; } = A.Fake<IReadModelRepository<Order>>();

    // The real fake behind a wrapper, so tests can assert what was charged.
    public IPaymentGateway PaymentGateway { get; } = A.Fake<IPaymentGateway>(options => options.Wrapping(new FakePaymentGateway()));

    // Any call to any member throws, so a broker call anywhere in a request fails that request.
    public IConnection UnreachableBroker { get; } = A.Fake<IConnection>(options => options.Strict());

    public CashierWebApplicationFactory()
    {
        _repository = A.Fake<IRepository>();
        _productRepository = A.Fake<IReadModelRepository<Product>>();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.ConfigureServices(services =>
        {
            var repositoryDescriptor = services.SingleOrDefault(
                d => d.ServiceType == typeof(IRepository));
            services.Remove(repositoryDescriptor!);

            var connectionDescriptor = services.SingleOrDefault(
                d => d.ServiceType == typeof(IConnection));
            services.Remove(connectionDescriptor!);

            // The strict broker fails any call, and the consumer's StartAsync opens channels.
            services.Remove(services.Single(
                d => d.ServiceType == typeof(IHostedService) && d.ImplementationType == typeof(RabbitMqConsumerService)));

            services.RemoveAll<IReadModelWriter<Product>>();
            services.RemoveAll<IPaymentGateway>();

            services.AddSingleton(_repository);
            services.AddSingleton(_productRepository);
            services.AddSingleton(FakeProductWriter);
            services.AddSingleton(FakeOrderRepository);
            services.AddSingleton(PaymentGateway);
            // Registered as an instance, so the container never calls Dispose on the strict fake.
            services.AddSingleton(UnreachableBroker);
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

        builder.UseEnvironment("Tests");
    }
}
