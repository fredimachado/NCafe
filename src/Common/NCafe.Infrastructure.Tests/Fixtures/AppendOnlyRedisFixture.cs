using StackExchange.Redis;
using Testcontainers.Redis;

namespace NCafe.Infrastructure.Tests.Fixtures;

// Redis with an append-only file, as the AppHost and compose run it, so WAITAOF can confirm a local fsync.
public class AppendOnlyRedisFixture : IAsyncLifetime
{
    private readonly RedisContainer _container = new RedisBuilder("redis:8.10").Build();

    // Keeps the default 5 s timeouts: the 1 s timeouts of RedisFixture are shorter than an everysec fsync.
    public string ConnectionString => _container.GetConnectionString();

    // For CONFIG, CLIENT KILL and CLIENT LIST, which the code under test never sends.
    public string AdminConnectionString => $"{ConnectionString},allowAdmin=true";

    public string Host => _container.Hostname;

    public int Port => _container.GetMappedPublicPort(RedisBuilder.RedisPort);

    // The fsync policy the tests run with. "always" fsyncs every write at once, so no test waits on the clock.
    protected virtual string AppendFsync => "always";

    public async Task<IConnectionMultiplexer> ConnectAdminAsync() =>
        await ConnectionMultiplexer.ConnectAsync(AdminConnectionString);

    public async Task InitializeAsync()
    {
        await _container.StartAsync();

        await using var admin = await ConnectAdminAsync();
        var database = admin.GetDatabase();
        await database.ExecuteAsync("CONFIG", "SET", "appendonly", "yes");
        await database.ExecuteAsync("CONFIG", "SET", "appendfsync", "always");
        // Enabling the AOF starts a rewrite; WAITAOF with no timeout returns once a write is fsynced to the new file.
        await database.StringSetAsync("fixture:ready", "1");
        await database.ExecuteAsync("WAITAOF", 1, 0, 0);
        await database.ExecuteAsync("CONFIG", "SET", "appendfsync", AppendFsync);
    }

    public Task DisposeAsync() => _container.DisposeAsync().AsTask();
}

// AOF stays on, but Redis never fsyncs it itself, so WAITAOF never counts a local fsync and replies [0,0] when its
// timeout ends, however long that is.
public sealed class NeverFsyncedRedisFixture : AppendOnlyRedisFixture
{
    protected override string AppendFsync => "no";
}
