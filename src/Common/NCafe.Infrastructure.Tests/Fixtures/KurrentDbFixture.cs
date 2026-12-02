using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using KurrentDB.Client;
using System.Net;

namespace NCafe.Infrastructure.Tests.Fixtures;

public sealed class KurrentDbFixture : IAsyncLifetime
{
    private const int Port = 2113;

    // '$ce-' category streams need the standard projections.
    private readonly IContainer _container = new ContainerBuilder("docker.kurrent.io/kurrent-latest/kurrentdb:26.1.1")
        .WithEnvironment("KURRENTDB_INSECURE", "true")
        .WithEnvironment("KURRENTDB_RUN_PROJECTIONS", "All")
        .WithEnvironment("KURRENTDB_START_STANDARD_PROJECTIONS", "true")
        .WithPortBinding(Port, assignRandomHostPort: true)
        .WithWaitStrategy(Wait.ForUnixContainer()
            .UntilHttpRequestIsSucceeded(request => request.ForPort(Port).ForPath("/health/live")
                .ForStatusCode(HttpStatusCode.NoContent)))
        .Build();

    private KurrentDBClient? _client;

    // Short keepalives, so a paused server drops a subscription within about 4 seconds.
    public string ConnectionString =>
        $"esdb://{_container.Hostname}:{_container.GetMappedPublicPort(Port)}?tls=false&keepAliveInterval=1000&keepAliveTimeout=1000";

    public KurrentDBClient Client => _client ?? throw new InvalidOperationException("The fixture is not initialized.");

    public Task PauseAsync() => _container.PauseAsync();

    public Task UnpauseAsync() => _container.UnpauseAsync();

    public async Task InitializeAsync()
    {
        await _container.StartAsync();
        _client = new KurrentDBClient(KurrentDBClientSettings.Create(ConnectionString));
    }

    public async Task DisposeAsync()
    {
        if (_client is not null)
        {
            await _client.DisposeAsync();
        }

        await _container.DisposeAsync();
    }
}
