using Microsoft.Extensions.Options;
using Yarp.ReverseProxy.Forwarder;

namespace NCafe.Gateway;

// ConfigureHttpClient's callback has no IServiceProvider; apply the validated Upstream option here.
internal sealed class UpstreamForwarderHttpClientFactory(
    ILogger<ForwarderHttpClientFactory> logger,
    IOptions<UpstreamConnectionOptions> upstreamConnection)
    : ForwarderHttpClientFactory(logger)
{
    protected override void ConfigureHandler(ForwarderHttpClientContext context, SocketsHttpHandler handler)
    {
        base.ConfigureHandler(context, handler);
        if (upstreamConnection.Value.PooledConnectionLifetime is { } lifetime)
        {
            handler.PooledConnectionLifetime = lifetime;
        }
    }
}
