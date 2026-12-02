using Microsoft.Extensions.Options;
using NCafe.Core.ReadModels;
using StackExchange.Redis;

namespace NCafe.Infrastructure.ReadModels;

internal sealed class RedisReadModelRepository<T>(IConnectionMultiplexer redis, IOptions<ReadModelSettings> settings)
    : IReadModelRepository<T> where T : ReadModel
{
    private readonly IDatabase _database = redis.GetDatabase();
    private readonly RedisKey _key = ReadModelKeys.For<T>(settings.Value.KeyPrefix);

    public async Task<T> GetById(Guid id)
    {
        var value = await _database.HashGetAsync(_key, id.ToString());
        return value.IsNull ? null : ReadModelJson.Deserialize<T>(value);
    }

    public async Task<IReadOnlyList<T>> GetAll()
    {
        var entries = await _database.HashGetAllAsync(_key);
        return [.. entries.Where(entry => entry.Name != ReadModelKeys.CheckpointField)
                          .Select(entry => ReadModelJson.Deserialize<T>(entry.Value))];
    }
}
