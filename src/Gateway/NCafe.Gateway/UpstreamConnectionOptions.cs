namespace NCafe.Gateway;

internal sealed class UpstreamConnectionOptions
{
    public const string SectionName = "Upstream";

    // How long a pooled connection to an upstream stays reusable. Unset keeps SocketsHttpHandler's default.
    // Zero opens a connection per forwarded request, so a balancer that picks per connection spreads requests.
    public TimeSpan? PooledConnectionLifetime { get; set; }
}
