using StackExchange.Redis;
using Testcontainers.Redis;

namespace NCafe.Infrastructure.Tests.Fixtures;

public sealed class RedisFixture : IAsyncLifetime
{
    private readonly RedisContainer _container = new RedisBuilder("redis:8.10").Build();

    // Short timeouts, so a command against a paused container fails within about 2 seconds.
    public string ConnectionString => $"{DefaultTimeoutsConnectionString},asyncTimeout=1000,syncTimeout=1000";

    // The client's default timeouts, for tests that never pause the container.
    public string DefaultTimeoutsConnectionString => _container.GetConnectionString();

    public async Task<IConnectionMultiplexer> ConnectAsync() => await ConnectionMultiplexer.ConnectAsync(ConnectionString);

    public Task PauseAsync() => _container.PauseAsync();

    public Task UnpauseAsync() => _container.UnpauseAsync();

    public Task InitializeAsync() => _container.StartAsync();

    public Task DisposeAsync() => _container.DisposeAsync().AsTask();
}
