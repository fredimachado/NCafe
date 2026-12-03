using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using NCafe.Core.ReadModels;
using NCafe.Infrastructure.ReadModels;
using NCafe.Infrastructure.Tests.Fixtures;
using Shouldly;
using StackExchange.Redis;

namespace NCafe.Infrastructure.Tests.ReadModels;

public sealed class RedisReadModelWriterTests(AppendOnlyRedisFixture redis) : IClassFixture<AppendOnlyRedisFixture>
{
    private const string WriterName = ReadModelWriterConnection.ClientName;

    // The commands the assertions look at; everything else StackExchange.Redis sends (SELECT, SCRIPT LOAD, heartbeats)
    // is left out.
    private static readonly HashSet<string> Watched = ["CLIENT ID", "HGET", "HSET", "EVAL", "EVALSHA", "WAITAOF"];

    // The commands that write, or wait for a write to be fsynced.
    private static readonly HashSet<string> Writes = ["HSET", "EVAL", "EVALSHA", "WAITAOF"];

    private readonly string _keyPrefix = $"t-{Guid.NewGuid():N}";

    [Fact]
    public async Task PutIfNewer_StoresAbsentModel()
    {
        using var connection = new ReadModelWriterConnection(redis.ConnectionString);
        var writer = CreateWriter(connection);
        var widget = NewWidget("v1", version: 1);

        await writer.PutIfNewer(widget);

        (await Read(widget.Id)).ShouldBeEquivalentTo(widget);
    }

    [Fact]
    public async Task PutIfNewer_ReplacesALowerVersion()
    {
        using var connection = new ReadModelWriterConnection(redis.ConnectionString);
        var writer = CreateWriter(connection);
        var first = NewWidget("v1", version: 1);
        var second = NewWidget("v2", first.Id, version: 2);

        await writer.PutIfNewer(first);
        await writer.PutIfNewer(second);

        (await Read(first.Id)).ShouldBeEquivalentTo(second);
    }

    [Theory]
    [InlineData(2, 1)]
    [InlineData(2, 2)]
    public async Task PutIfNewer_KeepsTheStoredModel_WhenItsVersionIsSameOrHigher(long storedVersion, long incomingVersion)
    {
        using var connection = new ReadModelWriterConnection(redis.ConnectionString);
        var writer = CreateWriter(connection);
        var stored = NewWidget("stored", version: storedVersion);

        await writer.PutIfNewer(stored);
        await writer.PutIfNewer(NewWidget("incoming", stored.Id, incomingVersion));

        (await Read(stored.Id)).ShouldBeEquivalentTo(stored);
    }

    [Fact]
    public async Task PutIfNewer_RunsTheBracketOnTheWritersOwnSocket()
    {
        await using var monitor = await RedisMonitor.Start(redis);
        using var connection = new ReadModelWriterConnection(redis.ConnectionString);
        var writer = CreateWriter(connection);
        await writer.PutIfNewer(NewWidget("warm-up"));

        var window = await monitor.Window(() => writer.PutIfNewer(NewWidget("v1")));

        var (address, steps) = Bracket(window);
        ScriptBracket(steps).ShouldBe(["CLIENT ID", "EVAL", "WAITAOF", "CLIENT ID"]);
        steps[2].Arguments.ShouldBe(["1", "0", "2000"]);
        (await monitor.Clients(WriterName)).Select(client => client.Address).ShouldContain(address);
    }

    [Fact]
    public async Task PutIfNewer_StaleWriteOnASecondWriter_WritesBackAndWaitsOnItsOwnSocket()
    {
        await using var monitor = await RedisMonitor.Start(redis);
        using var hostA = CreateHost("shared-a");
        using var hostB = CreateHost("shared-b");
        var writerA = hostA.Services.GetRequiredService<IReadModelWriter<Widget>>();
        var writerB = hostB.Services.GetRequiredService<IReadModelWriter<Widget>>();
        // Connects each host's shared multiplexer, the one the service reads with.
        await hostA.Services.GetRequiredService<IConnectionMultiplexer>().GetDatabase().PingAsync();
        await hostB.Services.GetRequiredService<IConnectionMultiplexer>().GetDatabase().PingAsync();
        var socketA = Bracket(await monitor.Window(() => writerA.PutIfNewer(NewWidget("warm-up-a")))).Address;
        var socketB = Bracket(await monitor.Window(() => writerB.PutIfNewer(NewWidget("warm-up-b")))).Address;
        socketB.ShouldNotBe(socketA, "each writer needs its own interactive socket");
        var v2 = NewWidget("v2", version: 2);

        var window1 = await monitor.Window(() => writerA.PutIfNewer(v2));
        var window2 = await monitor.Window(() => writerB.PutIfNewer(NewWidget("v1", v2.Id, version: 1)));

        var (addressA, stepsA) = Bracket(window1);
        addressA.ShouldBe(socketA);
        ScriptBracket(stepsA).ShouldBe(["CLIENT ID", "EVAL", "WAITAOF", "CLIENT ID"]);
        var (addressB, steps) = Bracket(window2);
        addressB.ShouldBe(socketB);
        ScriptBracket(steps).ShouldBe(["CLIENT ID", "EVAL", "WAITAOF", "CLIENT ID"]);
        (await monitor.Clients(WriterName)).Select(client => client.Address).ShouldContain(addressB);

        // The script's own commands follow its EVAL: the stored v2 is read, then written back unchanged.
        var evalIndex = window2.ToList().FindIndex(line => line.Address == addressB && line.Name is "EVAL" or "EVALSHA");
        var script = window2.Skip(evalIndex + 1).TakeWhile(line => line.IsScript).ToList();
        script.Select(line => line.Name).ShouldBe(["HGET", "HSET"]);
        await using var reader = await ConnectionMultiplexer.ConnectAsync(redis.ConnectionString);
        var stored = (string)(await reader.GetDatabase().HashGetAsync(Key, v2.Id.ToString()))!;
        script[1].Arguments.ShouldBe([Key, v2.Id.ToString(), stored]);

        (await Read(v2.Id)).ShouldBeEquivalentTo(v2);
    }

    [Fact]
    public async Task PutIfNewer_FromTwoWritersConcurrently_KeepsTheHighestVersion()
    {
        using var hostA = CreateHost("shared-a");
        using var hostB = CreateHost("shared-b");
        var writerA = hostA.Services.GetRequiredService<IReadModelWriter<Widget>>();
        var writerB = hostB.Services.GetRequiredService<IReadModelWriter<Widget>>();
        var id = Guid.NewGuid();
        var versions = Enumerable.Range(0, 20).ToArray();
        Random.Shared.Shuffle(versions);

        await Task.WhenAll(versions.Select((version, index) =>
            (index % 2 == 0 ? writerA : writerB).PutIfNewer(NewWidget($"v{version}", id, version))));

        var stored = await Read(id);
        stored.Version.ShouldBe(19);
        stored.Name.ShouldBe("v19");
    }

    [Fact]
    public async Task AddIfAbsent_StoresAbsentModel()
    {
        using var connection = new ReadModelWriterConnection(redis.ConnectionString);
        var writer = CreateWriter(connection);
        var widget = NewWidget("v1");

        await writer.AddIfAbsent(widget);

        (await Read(widget.Id)).ShouldBeEquivalentTo(widget);
    }

    [Fact]
    public async Task AddIfAbsent_LeavesStoredModelUnchanged()
    {
        using var connection = new ReadModelWriterConnection(redis.ConnectionString);
        var writer = CreateWriter(connection);
        var first = NewWidget("v1");

        await writer.AddIfAbsent(first);
        await writer.AddIfAbsent(NewWidget("v2", first.Id));

        (await Read(first.Id)).ShouldBeEquivalentTo(first);
    }

    [Fact]
    public async Task Put_ReplacesStoredModel()
    {
        using var connection = new ReadModelWriterConnection(redis.ConnectionString);
        var writer = CreateWriter(connection);
        var first = NewWidget("v1");
        var second = NewWidget("v2", first.Id);

        await writer.Put(first);
        await writer.Put(second);

        (await Read(first.Id)).ShouldBeEquivalentTo(second);
    }

    [Fact]
    public async Task Put_StoresAbsentModel()
    {
        using var connection = new ReadModelWriterConnection(redis.ConnectionString);
        var writer = CreateWriter(connection);
        var widget = NewWidget("v1");

        await writer.Put(widget);

        (await Read(widget.Id)).ShouldBeEquivalentTo(widget);
    }

    [Fact]
    public async Task Put_RunsTheBracketOnTheWritersOwnSocket()
    {
        await using var monitor = await RedisMonitor.Start(redis);
        using var connection = new ReadModelWriterConnection(redis.ConnectionString);
        var writer = CreateWriter(connection);
        await writer.Put(NewWidget("warm-up"));

        var window = await monitor.Window(() => writer.Put(NewWidget("v1")));

        var (address, steps) = Bracket(window);
        steps.Select(line => line.Name).ShouldBe(["CLIENT ID", "HSET", "WAITAOF", "CLIENT ID"]);
        steps[2].Arguments.ShouldBe(["1", "0", "2000"]);
        (await monitor.Clients(WriterName)).Select(client => client.Address).ShouldContain(address);
    }

    [Fact]
    public async Task RepeatedCreate_OnASecondWriter_WritesBackAndWaitsOnItsOwnSocket()
    {
        await using var monitor = await RedisMonitor.Start(redis);
        using var hostA = CreateHost("shared-a");
        using var hostB = CreateHost("shared-b");
        var writerA = hostA.Services.GetRequiredService<IReadModelWriter<Widget>>();
        var writerB = hostB.Services.GetRequiredService<IReadModelWriter<Widget>>();
        // Connects each host's shared multiplexer, the one the service reads with.
        await hostA.Services.GetRequiredService<IConnectionMultiplexer>().GetDatabase().PingAsync();
        await hostB.Services.GetRequiredService<IConnectionMultiplexer>().GetDatabase().PingAsync();
        var socketA = Bracket(await monitor.Window(() => writerA.AddIfAbsent(NewWidget("warm-up-a")))).Address;
        var socketB = Bracket(await monitor.Window(() => writerB.AddIfAbsent(NewWidget("warm-up-b")))).Address;
        socketB.ShouldNotBe(socketA, "each writer needs its own interactive socket");
        var v1 = NewWidget("v1");

        var window1 = await monitor.Window(() => writerA.AddIfAbsent(v1));
        var window2 = await monitor.Window(() => writerB.AddIfAbsent(NewWidget("v2", v1.Id)));

        var (addressA, stepsA) = Bracket(window1);
        addressA.ShouldBe(socketA);
        ScriptBracket(stepsA).ShouldBe(["CLIENT ID", "EVAL", "WAITAOF", "CLIENT ID"]);
        var (addressB, steps) = Bracket(window2);
        addressB.ShouldBe(socketB);
        ScriptBracket(steps).ShouldBe(["CLIENT ID", "EVAL", "WAITAOF", "CLIENT ID"]);
        (await monitor.Clients(WriterName)).Select(client => client.Address).ShouldContain(addressB);

        // The script's own commands follow its EVAL: the stored value is read, then written back unchanged.
        var evalIndex = window2.ToList().FindIndex(line => line.Address == addressB && line.Name is "EVAL" or "EVALSHA");
        var script = window2.Skip(evalIndex + 1).TakeWhile(line => line.IsScript).ToList();
        script.Select(line => line.Name).ShouldBe(["HGET", "HSET"]);
        await using var reader = await ConnectionMultiplexer.ConnectAsync(redis.ConnectionString);
        var stored = (string)(await reader.GetDatabase().HashGetAsync(Key, v1.Id.ToString()))!;
        script[1].Arguments.ShouldBe([Key, v1.Id.ToString(), stored]);

        (await Read(v1.Id)).ShouldBeEquivalentTo(v1);
    }

    [Fact]
    public async Task Reconnect_BetweenWriteAndWaitaof_FailsTheAttempt_AndTheRetryRewrites()
    {
        await using var monitor = await RedisMonitor.Start(redis);
        await using var admin = await redis.ConnectAdminAsync();
        using var connection = new ReadModelWriterConnection(redis.ConnectionString);
        var writer = CreateWriter(connection);
        await writer.Put(NewWidget("warm-up"));
        var widget = NewWidget("v1");
        string? victimAddress = null;

        var failure = await Should.ThrowAsync<RedisConnectionException>(() => writer.WriteDurably(async database =>
        {
            await database.HashSetAsync(Key, widget.Id.ToString(), ReadModelJson.Serialize(widget));
            var victim = (long)await database.ExecuteAsync("CLIENT", "ID");
            victimAddress = (await monitor.Clients(WriterName)).Single(client => client.Id == victim).Address;
            await admin.GetDatabase().ExecuteAsync("CLIENT", "KILL", "ID", victim);
            // So WAITAOF goes out on the new socket.
            await WaitUntilReconnected(database, victim);
        }));

        failure.Message.ShouldContain("connection changed");
        var before = failure.Data["before"].ShouldBeOfType<ConnectionMark>();
        var after = failure.Data["after"].ShouldBeOfType<ConnectionMark>();
        after.ClientId.ShouldNotBe(before.ClientId);
        after.Sockets.ShouldBeGreaterThan(before.Sockets);

        // What the consumer's next attempt runs.
        var window = await monitor.Window(() => writer.Put(widget));

        var (address, steps) = Bracket(window);
        steps.Select(line => line.Name).ShouldBe(["CLIENT ID", "HSET", "WAITAOF", "CLIENT ID"]);
        address.ShouldNotBe(victimAddress);
        (await Read(widget.Id)).ShouldBeEquivalentTo(widget);
    }

    [Theory]
    [InlineData(5, 1, 5, 1, false)]
    [InlineData(5, 1, 9, 2, true)]
    [InlineData(5, 1, 9, 1, true)]
    [InlineData(5, 1, 5, 2, true)] // A new socket with a reused id after a Redis restart.
    public void EnsureSameConnection_ThrowsWhenEitherPartOfTheMarkChanged(
        long beforeId, long beforeSockets, long afterId, long afterSockets, bool throws)
    {
        var before = new ConnectionMark(beforeId, beforeSockets);
        var after = new ConnectionMark(afterId, afterSockets);

        var check = () => RedisReadModelWriter<Widget>.EnsureSameConnection(before, after);

        if (throws)
        {
            check.ShouldThrow<RedisConnectionException>();
        }
        else
        {
            check.ShouldNotThrow();
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void WriterAndProjectionForOneModel_StopsRegistration(bool writerFirst)
    {
        var builder = CreateBuilder(redis.ConnectionString);
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["EventStore:EnableProjections"] = "true" });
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

    [Fact]
    public void TwoEndpoints_StopRegistration()
    {
        var builder = CreateBuilder($"{redis.ConnectionString},localhost:1");
        builder.AddRedisReadModels("redis");

        Should.Throw<InvalidOperationException>(() => builder.AddReadModelWriter<Widget>("redis"));
    }

    [Fact]
    public async Task TwoEndpoints_RefuseToWrite()
    {
        using var connection = new ReadModelWriterConnection($"{redis.ConnectionString},localhost:1");
        var writer = CreateWriter(connection);
        var widget = NewWidget("v1");

        await Should.ThrowAsync<ArgumentException>(() => writer.Put(widget));

        (await Read(widget.Id)).ShouldBeNull();
    }

    private string Key => ReadModelKeys.For<Widget>(_keyPrefix).ToString();

    // A write's bracket: the watched commands sent on the socket that sent the window's one WAITAOF. Commands on other
    // sockets (pub/sub handshakes, the monitor's own connection) cannot interleave with it, but none of them may write:
    // WAITAOF covers only its own socket's writes.
    private static (string Address, IReadOnlyList<MonitorLine> Steps) Bracket(IReadOnlyList<MonitorLine> window)
    {
        var address = window.Where(line => line.Name == "WAITAOF").Select(line => line.Address).ShouldHaveSingleItem();
        window.Where(line => !line.IsScript && line.Address != address && Writes.Contains(line.Name))
              .ShouldBeEmpty("a write went over another socket than its WAITAOF");
        return (address, [.. window.Where(line => line.Address == address && !line.IsScript && Watched.Contains(line.Name))]);
    }

    // The script is sent as EVAL until Redis has cached it, then as EVALSHA.
    private static IEnumerable<string> ScriptBracket(IReadOnlyList<MonitorLine> steps) =>
        steps.Select(line => line.Name is "EVALSHA" ? "EVAL" : line.Name);

    private static async Task WaitUntilReconnected(IDatabase database, long victim)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while (true)
        {
            deadline.Token.ThrowIfCancellationRequested();
            try
            {
                if ((long)await database.ExecuteAsync("CLIENT", "ID") != victim)
                {
                    return;
                }
            }
            catch (RedisConnectionException)
            {
                // The killed socket; the next try goes to the backlog or the new socket.
            }
        }
    }

    private RedisReadModelWriter<Widget> CreateWriter(ReadModelWriterConnection connection) =>
        new(connection, Options.Create(new ReadModelSettings { KeyPrefix = _keyPrefix }));

    private async Task<Widget> Read(Guid id)
    {
        await using var shared = await ConnectionMultiplexer.ConnectAsync(redis.ConnectionString);
        var repository = new RedisReadModelRepository<Widget>(shared, Options.Create(new ReadModelSettings { KeyPrefix = _keyPrefix }));
        return await repository.GetById(id);
    }

    private IHost CreateHost(string sharedName)
    {
        var builder = CreateBuilder($"{redis.ConnectionString},name={sharedName}");
        builder.AddRedisReadModels("redis");
        builder.AddReadModelWriter<Widget>("redis");
        return builder.Build();
    }

    private HostApplicationBuilder CreateBuilder(string connectionString)
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Configuration.Sources.Clear();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:redis"] = connectionString,
            ["ReadModels:KeyPrefix"] = _keyPrefix,
        });
        return builder;
    }

    private static Widget NewWidget(string name, Guid? id = null, long version = 0) => new()
    {
        Id = id ?? Guid.NewGuid(),
        Version = version,
        Name = name,
        Count = 1,
        Price = 2.5m,
        CreatedAt = DateTimeOffset.UtcNow,
        Parts = [new WidgetPart { Name = "part", Quantity = 1 }],
    };
}
