using Microsoft.Extensions.Options;
using NCafe.Infrastructure.ReadModels;
using NCafe.Infrastructure.Tests.Fixtures;
using Shouldly;
using StackExchange.Redis;

namespace NCafe.Infrastructure.Tests.ReadModels;

// A Redis crash between the write and the fsync cannot be staged deterministically. These tests pin the parts that make
// it safe: WAITAOF follows the write, and a reply without a local fsync throws. RedisReadModelWriterTests pins that the
// write and WAITAOF run on one socket of one standalone server.
public sealed class RedisReadModelWriterDurabilityTests(RedisFixture withoutAof, NeverFsyncedRedisFixture neverFsynced)
    : IClassFixture<RedisFixture>, IClassFixture<NeverFsyncedRedisFixture>
{
    private readonly string _keyPrefix = $"t-{Guid.NewGuid():N}";

    [Fact]
    public async Task WithoutAppendOnlyFile_WritesThrow_ButAreApplied()
    {
        using var connection = new ReadModelWriterConnection(withoutAof.ConnectionString);
        var writer = CreateWriter(connection);
        var added = NewWidget("added");
        var put = NewWidget("put");
        var newer = NewWidget("put-if-newer");

        // Applied (visible) but not acknowledged: the caller must not ack, and a redelivery writes it again.
        (await Should.ThrowAsync<RedisServerException>(() => writer.AddIfAbsent(added))).Message.ShouldContain("WAITAOF");
        (await Read(withoutAof.ConnectionString, added.Id)).ShouldBeEquivalentTo(added);
        (await Should.ThrowAsync<RedisServerException>(() => writer.Put(put))).Message.ShouldContain("WAITAOF");
        (await Read(withoutAof.ConnectionString, put.Id)).ShouldBeEquivalentTo(put);
        (await Should.ThrowAsync<RedisServerException>(() => writer.PutIfNewer(newer))).Message.ShouldContain("WAITAOF");
        (await Read(withoutAof.ConnectionString, newer.Id)).ShouldBeEquivalentTo(newer);
    }

    // Lasts FsyncTimeout, but the outcome does not depend on timing: with appendfsync no the reply is [0,0] however long
    // WAITAOF waits.
    [Fact]
    public async Task WhenRedisNeverFsyncs_PutThrowsTimeout()
    {
        using var connection = new ReadModelWriterConnection(neverFsynced.ConnectionString);
        var writer = CreateWriter(connection);

        await Should.ThrowAsync<TimeoutException>(() => writer.Put(NewWidget("v1")));
    }

    public static TheoryData<string, RedisResult, Type?> WaitaofReplies => new()
    {
        { "[1,0]", Reply(1, 0), null },
        { "[0,0]", Reply(0, 0), typeof(TimeoutException) },
        { "integer", RedisResult.Create((RedisValue)1), typeof(InvalidDataException) },
        { "[1]", RedisResult.Create([RedisResult.Create((RedisValue)1)]), typeof(InvalidDataException) },
    };

    [Theory]
    [MemberData(nameof(WaitaofReplies))]
    public void EnsureFsynced_AcceptsOnlyALocalFsync(string _, RedisResult reply, Type? expected)
    {
        var check = () => RedisReadModelWriter<Widget>.EnsureFsynced(reply);

        if (expected is null)
        {
            check.ShouldNotThrow();
        }
        else
        {
            check.ShouldThrow(expected);
        }
    }

    private static RedisResult Reply(long local, long replicas) =>
        RedisResult.Create([RedisResult.Create((RedisValue)local), RedisResult.Create((RedisValue)replicas)]);

    private RedisReadModelWriter<Widget> CreateWriter(ReadModelWriterConnection connection) =>
        new(connection, Options.Create(new ReadModelSettings { KeyPrefix = _keyPrefix }));

    private async Task<Widget> Read(string connectionString, Guid id)
    {
        await using var shared = await ConnectionMultiplexer.ConnectAsync(connectionString);
        var repository = new RedisReadModelRepository<Widget>(shared, Options.Create(new ReadModelSettings { KeyPrefix = _keyPrefix }));
        return await repository.GetById(id);
    }

    private static Widget NewWidget(string name) => new()
    {
        Id = Guid.NewGuid(),
        Name = name,
        Count = 1,
        Price = 2.5m,
        CreatedAt = DateTimeOffset.UtcNow,
        Parts = [new WidgetPart { Name = "part", Quantity = 1 }],
    };
}
