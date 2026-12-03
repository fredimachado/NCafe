using FakeItEasy;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using RabbitMQ.Client;

namespace NCafe.Cashier.Worker.Tests;

public sealed class CashierWorkerFactory : WebApplicationFactory<Program>
{
    public IReadOnlyList<Type> RegisteredHostedServices { get; private set; } = [];

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Tests");
        builder.ConfigureTestServices(services =>
        {
            var hosted = services.Where(d => d.ServiceType == typeof(IHostedService)
                && d.ImplementationType?.Assembly.GetName().Name?.StartsWith("NCafe.") == true).ToList();
            RegisteredHostedServices = [.. hosted.Select(d => d.ImplementationType!)];

            // Inspect the registrations without running anything against the developer's services.
            hosted.ForEach(d => services.Remove(d));
            services.RemoveAll<IConnection>();
            services.AddSingleton(A.Fake<IConnection>(options => options.Strict()));
        });
    }
}
