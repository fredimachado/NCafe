using StackExchange.Redis;
using System.Text.Json;

namespace NCafe.Infrastructure.ReadModels;

internal static class ReadModelJson
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    public static byte[] Serialize<T>(T model) => JsonSerializer.SerializeToUtf8Bytes(model, Options);

    public static T Deserialize<T>(RedisValue value) =>
        JsonSerializer.Deserialize<T>((byte[])value, Options)
        ?? throw new InvalidDataException($"Stored {typeof(T).Name} is JSON null.");
}
