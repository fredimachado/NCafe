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

    private readonly string _keyPrefix = $"t-{Guid.NewGuid():N}";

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
        var existing = await monitor.Clients(WriterName);
        using var connection = new ReadModelWriterConnection(redis.ConnectionString);
        var writer = CreateWriter(connection);
        await writer.Put(NewWidget("warm-up"));
        await monitor.WaitForNewPubSubClients(WriterName, 1, existing);

        var window = await monitor.Window(() => writer.Put(NewWidget("v1")));

        var steps = await WatchedSteps(monitor, window);
        steps.Select(line => line.Name).ShouldBe(["CLIENT ID", "HSET", "WAITAOF", "CLIENT ID"]);
        steps[2].Arguments.ShouldBe(["1", "0", "2000"]);
        var address = steps.Select(line => line.Address).Distinct().ShouldHaveSingleItem();
        (await monitor.Clients(WriterName)).Select(client => client.Address).ShouldContain(address);
    }

    [Fact]
    public async Task RepeatedCreate_OnASecondWriter_WritesBackAndWaitsOnItsOwnSocket()
    {
        await using var monitor = await RedisMonitor.Start(redis);
        var existingWriters = await monitor.Clients(WriterName);
        using var hostA = CreateHost("shared-a");
        using var hostB = CreateHost("shared-b");
        var writerA = hostA.Services.GetRequiredService<IReadModelWriter<Widget>>();
        var writerB = hostB.Services.GetRequiredService<IReadModelWriter<Widget>>();
        // Connects each host's shared multiplexer, the one the service reads with.
        await hostA.Services.GetRequiredService<IConnectionMultiplexer>().GetDatabase().PingAsync();
        await hostB.Services.GetRequiredService<IConnectionMultiplexer>().GetDatabase().PingAsync();
        await writerA.AddIfAbsent(NewWidget("warm-up-a"));
        await writerB.AddIfAbsent(NewWidget("warm-up-b"));
        await monitor.WaitForNewPubSubClients(WriterName, 2, existingWriters);
        await monitor.WaitForNewPubSubClients("shared-a", 1, []);
        await monitor.WaitForNewPubSubClients("shared-b", 1, []);
        var v1 = NewWidget("v1");

        var window1 = await monitor.Window(() => writerA.AddIfAbsent(v1));
        var window2 = await monitor.Window(() => writerB.AddIfAbsent(NewWidget("v2", v1.Id)));

        var addressA = (await WatchedSteps(monitor, window1)).Select(line => line.Address).Distinct().ShouldHaveSingleItem();
        var steps = await WatchedSteps(monitor, window2);
        steps.Select(line => line.Name is "EVALSHA" ? "EVAL" : line.Name).ShouldBe(["CLIENT ID", "EVAL", "WAITAOF", "CLIENT ID"]);
        var addressB = steps.Select(line => line.Address).Distinct().ShouldHaveSingleItem();
        addressB.ShouldNotBe(addressA);
        (await monitor.Clients(WriterName)).Select(client => client.Address).ShouldContain(addressB);

        // The script's own commands follow its EVAL: the stored value is read, then written back unchanged.
        var evalIndex = window2.ToList().FindIndex(line => line.Address == addressB && line.Name is "EVAL" or "EVALSHA");
        var script = window2.Skip(evalIndex + 1).TakeWhile(line => line.IsScript).ToList();
        script.Select(line => line.Name).ShouldBe(["HGET", "HSET"]);
        await using var reader = await ConnectionMultiplexer.ConnectAsync(redis.ConnectionString);
        var stored = (string)(await reader.GetDatabase().HashGetAsync(Key, v1.Id.ToString()))!;
        script[1].Arguments.ShouldBe([Key, v1.Id.ToString(), stored]);

        // Nothing durable went over a shared multiplexer or writer A's socket.
        var others = (await monitor.Clients("shared-a")).Concat(await monitor.Clients("shared-b"))
            .Select(client => client.Address).Append(addressA).ToHashSet();
        window2.Where(line => others.Contains(line.Address))
               .Select(line => line.Name)
               .ShouldNotContain(name => name == "WAITAOF" || name == "EVAL" || name == "EVALSHA");

        (await Read(v1.Id)).ShouldBeEquivalentTo(v1);
    }

    [Fact]
    public async Task Reconnect_BetweenWriteAndWaitaof_FailsTheAttempt_AndTheRetryRewrites()
    {
        await using var monitor = await RedisMonitor.Start(redis);
        await using var admin = await redis.ConnectAdminAsync();
        var existing = await monitor.Clients(WriterName);
        using var connection = new ReadModelWriterConnection(redis.ConnectionString);
        var writer = CreateWriter(connection);
        await writer.Put(NewWidget("warm-up"));
        await monitor.WaitForNewPubSubClients(WriterName, 1, existing);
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

        var steps = await WatchedSteps(monitor, window);
        steps.Select(line => line.Name).ShouldBe(["CLIENT ID", "HSET", "WAITAOF", "CLIENT ID"]);
        steps.Select(line => line.Address).Distinct().ShouldHaveSingleItem().ShouldNotBe(victimAddress);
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

    // The watched commands, in order, from clients that are not in pub/sub mode and not a script.
    private static async Task<IReadOnlyList<MonitorLine>> WatchedSteps(RedisMonitor monitor, IReadOnlyList<MonitorLine> window)
    {
        var pubSub = await monitor.PubSubAddresses();
        return [.. window.Where(line => !line.IsScript && !pubSub.Contains(line.Address) && Watched.Contains(line.Name))];
    }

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

    private static Widget NewWidget(string name, Guid? id = null) => new()
    {
        Id = id ?? Guid.NewGuid(),
        Name = name,
        Count = 1,
        Price = 2.5m,
        CreatedAt = DateTimeOffset.UtcNow,
        Parts = [new WidgetPart { Name = "part", Quantity = 1 }],
    };
}
