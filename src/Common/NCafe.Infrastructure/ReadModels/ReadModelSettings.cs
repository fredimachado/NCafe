namespace NCafe.Infrastructure.ReadModels;

internal sealed class ReadModelSettings
{
    public const string SectionName = "ReadModels";

    public string KeyPrefix { get; set; }

    // No ':' (the key separator), so one service's key can never equal another's.
    public static bool IsValidKeyPrefix(string prefix) =>
        !string.IsNullOrEmpty(prefix) && prefix.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c == '-');
}
