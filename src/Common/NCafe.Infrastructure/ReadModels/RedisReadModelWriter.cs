using Microsoft.Extensions.Options;
using NCafe.Core.ReadModels;
using StackExchange.Redis;

namespace NCafe.Infrastructure.ReadModels;

internal sealed class RedisReadModelWriter<T>(ReadModelWriterConnection connection, IOptions<ReadModelSettings> settings)
    : IReadModelWriter<T> where T : AggregateReadModel
{
    // Bounded wait for the fsync. With one consumer channel per product queue (three), attempts queued on this
    // connection each return at the next everysec fsync, well inside the multiplexer's 5 s asyncTimeout. When Redis is
    // not fsyncing, a third queued WAITAOF can reach that timeout first; RedisTimeoutException is a TimeoutException,
    // transient like this one, so the message is retried either way.
    internal static readonly TimeSpan FsyncTimeout = TimeSpan.FromSeconds(2);

    // KEYS[1] the hash; ARGV[1] model id, ARGV[2] model JSON. Returns 1 when added, 0 when an entry was stored.
    // A stored entry is written back unchanged: WAITAOF covers only this client's own writes, so without a write a
    // repeated create could be acknowledged while another instance's write of the entry is not yet fsynced.
    private const string AddIfAbsentScript = """
        local current = redis.call('HGET', KEYS[1], ARGV[1])
        if current then
          redis.call('HSET', KEYS[1], ARGV[1], current)
          return 0
        end
        redis.call('HSET', KEYS[1], ARGV[1], ARGV[2])
        return 1
        """;

    // KEYS[1] the hash; ARGV[1] model id, ARGV[2] model JSON, ARGV[3] model Version. Returns 1 when stored, 0 when the
    // stored entry has the same or a higher version. The kept entry is written back unchanged: WAITAOF covers only this
    // client's own writes, so without a write a stale delivery could be acknowledged while another instance's newer
    // write is not yet fsynced. Reads "version" because ReadModelJson writes camelCase.
    private const string PutIfNewerScript = """
        local current = redis.call('HGET', KEYS[1], ARGV[1])
        if current and cjson.decode(current)['version'] >= tonumber(ARGV[3]) then
          redis.call('HSET', KEYS[1], ARGV[1], current)
          return 0
        end
        redis.call('HSET', KEYS[1], ARGV[1], ARGV[2])
        return 1
        """;

    private readonly IDatabase _database = connection.Database;
    private readonly RedisKey _key = ReadModelKeys.For<T>(settings.Value.KeyPrefix);

    public Task AddIfAbsent(T model) =>
        WriteDurably(database => database.ScriptEvaluateAsync(
            AddIfAbsentScript, [_key], [model.Id.ToString(), ReadModelJson.Serialize(model)], CommandFlags.DemandMaster));

    public Task Put(T model) =>
        WriteDurably(database => database.HashSetAsync(
            _key, model.Id.ToString(), ReadModelJson.Serialize(model), flags: CommandFlags.DemandMaster));

    public Task PutIfNewer(T model) =>
        WriteDurably(database => database.ScriptEvaluateAsync(
            PutIfNewerScript, [_key], [model.Id.ToString(), ReadModelJson.Serialize(model), model.Version],
            CommandFlags.DemandMaster));

    // One attempt, in this order, each command awaited before the next is sent, all on the writer's connection:
    //   1. mark (socket count, CLIENT ID)   2. the write   3. WAITAOF   4. mark (CLIENT ID, socket count)
    // WAITAOF waits only for writes this socket sent. If the socket changed anywhere between 1 and 4, WAITAOF may have
    // run on a socket that never sent the write and replied [1,0] at once, so the attempt fails as transient and the
    // caller runs the whole idempotent mutation again. Internal for the reconnect test (the write is the seam).
    internal async Task WriteDurably(Func<IDatabase, Task> write)
    {
        var before = await connection.MarkBefore();
        await write(_database);
        // WAITAOF numlocal numreplicas timeout-ms; no typed API in StackExchange.Redis 2.13.17, so ExecuteAsync.
        EnsureFsynced(await _database.ExecuteAsync(
            "WAITAOF", [1, 0, (long)FsyncTimeout.TotalMilliseconds], CommandFlags.DemandMaster));
        EnsureSameConnection(before, await connection.MarkAfter());
    }

    internal static void EnsureSameConnection(ConnectionMark before, ConnectionMark after)
    {
        if (before != after)
        {
            throw new RedisConnectionException(ConnectionFailureType.SocketClosed,
                $"The read-model writer's Redis connection changed during a write ({before} -> {after}), so WAITAOF " +
                "may not cover the write.")
            {
                // The reconnect test reads the writer's real marks from here.
                Data = { [nameof(before)] = before, [nameof(after)] = after },
            };
        }
    }

    // Reply: array [local fsyncs (0 or 1), replicas]. Fewer than one local fsync means the timeout passed.
    internal static void EnsureFsynced(RedisResult reply)
    {
        if (reply.Resp2Type != ResultType.Array || reply.Length != 2)
        {
            throw new InvalidDataException($"Unexpected WAITAOF reply: {reply}.");
        }

        if ((long)reply[0] < 1)
        {
            throw new TimeoutException($"Redis did not fsync the read-model write within {FsyncTimeout}.");
        }
    }
}
