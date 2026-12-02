using Microsoft.Extensions.Options;
using NCafe.Core.ReadModels;
using StackExchange.Redis;
using System.Globalization;

namespace NCafe.Infrastructure.ReadModels;

// The only writer of a projection's read models and its checkpoint.
internal sealed class RedisProjectionStore<T>(IConnectionMultiplexer redis, IOptions<ReadModelSettings> settings)
    where T : ReadModel
{
    // KEYS[1] the projection's hash; ARGV[1] the reserved checkpoint field, ARGV[2] expected checkpoint ('' = none stored),
    // ARGV[3] model id, ARGV[4] model JSON, ARGV[5] new checkpoint.
    // The HGET runs first, so a wrong-type key fails before any write. The only write is one HSET of the model field and
    // the checkpoint field, so both change or neither does, and an error never advances the checkpoint.
    private const string CommitScript = """
        local current = redis.call('HGET', KEYS[1], ARGV[1])
        if (ARGV[2] == '' and current) or (ARGV[2] ~= '' and current ~= ARGV[2]) then
          return {0, current}
        end
        redis.call('HSET', KEYS[1], ARGV[3], ARGV[4], ARGV[1], ARGV[5])
        return {1}
        """;

    private readonly IDatabase _database = redis.GetDatabase();
    private readonly RedisKey _key = ReadModelKeys.For<T>(settings.Value.KeyPrefix);

    // Null when no checkpoint is stored.
    public async Task<ulong?> GetCheckpoint() =>
        (ulong?)await _database.HashGetAsync(_key, ReadModelKeys.CheckpointField);

    // One HMGET of the model field and the checkpoint field, so the model is the one stored at exactly that checkpoint.
    // Model is null when the field is absent; Checkpoint is null when none is stored. Redis errors throw.
    public async Task<(T Model, ulong? Checkpoint)> ReadForUpdate(Guid id)
    {
        var values = await _database.HashGetAsync(_key, [id.ToString(), ReadModelKeys.CheckpointField]);
        var model = values[0].IsNull ? null : ReadModelJson.Deserialize<T>(values[0]);
        return (model, (ulong?)values[1]);
    }

    // Writes the model and the checkpoint, only if the stored checkpoint equals expectedCheckpoint (absent when null).
    // Redis errors and timeouts throw (RedisServerException, RedisTimeoutException, RedisConnectionException); they are
    // never reported as a Conflict.
    public async Task<CommitResult> TryCommit(T model, ulong position, ulong? expectedCheckpoint)
    {
        var result = await _database.ScriptEvaluateAsync(CommitScript,
            [_key],
            [ReadModelKeys.CheckpointField, expectedCheckpoint?.ToString(CultureInfo.InvariantCulture) ?? "",
             model.Id.ToString(), ReadModelJson.Serialize(model), position]);
        return Parse(result);
    }

    private static CommitResult Parse(RedisResult result) => result.Length switch
    {
        1 when IsInteger(result[0], 1) => new CommitResult.Committed(),
        2 when IsInteger(result[0], 0) => new CommitResult.Conflict((ulong?)result[1]),
        _ => throw new InvalidDataException($"Unexpected reply from the read-model commit script: {result}."),
    };

    private static bool IsInteger(RedisResult result, long value) =>
        result.Resp2Type == ResultType.Integer && (long)result == value;
}
