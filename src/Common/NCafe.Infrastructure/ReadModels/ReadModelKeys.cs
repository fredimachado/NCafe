using NCafe.Core.ReadModels;
using StackExchange.Redis;
using System.Text.Json;

namespace NCafe.Infrastructure.ReadModels;

internal static class ReadModelKeys
{
    // The checkpoint lives in the projection's hash. Model fields are Guid.ToString() in format D (hex digits and '-'),
    // which never contains '$', so no model id can equal this field.
    public const string CheckpointField = "$checkpoint";

    // One hash per projection. The model name matches the projection's '$ce-<model>' stream name.
    public static RedisKey For<T>(string keyPrefix) where T : ReadModel =>
        $"{keyPrefix}:{JsonNamingPolicy.CamelCase.ConvertName(typeof(T).Name)}";
}
