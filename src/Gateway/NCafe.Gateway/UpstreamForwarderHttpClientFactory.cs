using Yarp.ReverseProxy.Forwarder;

namespace NCafe.Gateway;

// ConfigureHttpClient's callback has no IServiceProvider and runs before Options ValidateOnStart.
// Read the bound section here when YARP builds each handler; leave negatives to ValidateOnStart
// so startup still fails with OptionsValidationException instead of a YARP-wrapped error.
internal sealed class UpstreamForwarderHttpClientFactory(
    ILogger<ForwarderHttpClientFactory> logger,
    IConfiguration configuration)
    : ForwarderHttpClientFactory(logger)
{
    protected override void ConfigureHandler(ForwarderHttpClientContext context, SocketsHttpHandler handler)
    {
        base.ConfigureHandler(context, handler);
        var lifetime = configuration.GetSection(UpstreamConnectionOptions.SectionName)
            .GetValue<TimeSpan?>("PooledConnectionLifetime");
        if (lifetime is { } value && value >= TimeSpan.Zero)
        {
            handler.PooledConnectionLifetime = value;
        }
    }
}
