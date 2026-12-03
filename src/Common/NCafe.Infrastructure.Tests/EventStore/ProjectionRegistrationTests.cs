using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using NCafe.Core.Projections;
using NCafe.Infrastructure.Tests.ReadModels;
using Shouldly;

namespace NCafe.Infrastructure.Tests.EventStore;

public sealed class ProjectionRegistrationTests
{
    [Fact]
    public void ProjectionService_IsRegisteredWithoutAFlag()
    {
        var services = new ServiceCollection()
            .AddEventStoreProjectionService<Widget>(new ConfigurationBuilder().Build());

        services.ShouldContain(descriptor => descriptor.ServiceType == typeof(IProjectionService<Widget>));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void WriterAndProjectionForOneModel_StopsRegistration(bool writerFirst)
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Configuration.Sources.Clear();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:redis"] = "localhost:6379",
            ["ReadModels:KeyPrefix"] = "registration-test",
        });
        builder.AddRedisReadModels("redis");

        Action addWriter = () => builder.AddReadModelWriter<Widget>("redis");
        Action addProjection = () => builder.Services.AddEventStoreProjectionService<Widget>(builder.Configuration);

        if (writerFirst)
        {
            addWriter();
            addProjection.ShouldThrow<InvalidOperationException>();
        }
        else
        {
            addProjection();
            addWriter.ShouldThrow<InvalidOperationException>();
        }
    }
}
