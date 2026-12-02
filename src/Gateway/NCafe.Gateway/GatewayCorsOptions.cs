namespace NCafe.Gateway;

internal sealed class GatewayCorsOptions
{
    public const string SectionName = "Cors";

    public string[] AllowedOrigins { get; set; } = [];

    // CORS matches the browser's serialized origin, including its canonical host and port.
    public static bool IsOrigin(string value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri)
        && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
        && value.All(character => char.IsAscii(character) && character != '@')
        && uri.GetLeftPart(UriPartial.Authority) == value;
}
