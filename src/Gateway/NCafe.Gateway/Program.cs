using Microsoft.AspNetCore.Cors.Infrastructure;
using Microsoft.Extensions.Options;
using NCafe.Gateway;
using Yarp.ReverseProxy.Forwarder;
using Yarp.ReverseProxy.Transforms;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();

builder.Services.AddOptions<GatewayCorsOptions>()
    .BindConfiguration(GatewayCorsOptions.SectionName)
    .Validate(
        options => options.AllowedOrigins is [_, ..] && options.AllowedOrigins.All(GatewayCorsOptions.IsOrigin),
        "Cors:AllowedOrigins must list one or more origins, each scheme://host[:port] with no path or trailing slash, for example http://localhost:5173.")
    .ValidateOnStart();
builder.Services.AddOptions<UpstreamConnectionOptions>()
    .BindConfiguration(UpstreamConnectionOptions.SectionName)
    .Validate(
        options => options.PooledConnectionLifetime is not { } lifetime || lifetime >= TimeSpan.Zero,
        "Upstream:PooledConnectionLifetime must be zero or positive, for example 00:00:00.");
builder.Services.AddCors();
builder.Services.AddOptions<CorsOptions>()
    .Configure<IOptions<GatewayCorsOptions>>((cors, gateway) => cors.AddDefaultPolicy(policy => policy
        .WithOrigins(gateway.Value.AllowedOrigins)
        .AllowAnyMethod()
        .AllowAnyHeader()));

builder.Services.AddReverseProxy()
    .LoadFromConfig(builder.Configuration.GetSection("ReverseProxy"))
    .AddServiceDiscoveryDestinationResolver()
    // Older API images can send wildcard CORS headers during a rollout.
    .AddTransforms(transforms => transforms.AddResponseTransform(context =>
    {
        var headers = context.HttpContext.Response.Headers;
        foreach (var name in headers.Keys.Where(key => key.StartsWith("Access-Control-", StringComparison.OrdinalIgnoreCase)).ToArray())
        {
            headers.Remove(name);
        }

        return ValueTask.CompletedTask;
    }));
builder.Services.AddSingleton<IForwarderHttpClientFactory, UpstreamForwarderHttpClientFactory>();

var app = builder.Build();

// Startup validation for Upstream: resolve once here so a bad lifetime fails with OptionsValidationException
// before MapReverseProxy builds handlers (that path would wrap the failure).
_ = app.Services.GetRequiredService<IOptions<UpstreamConnectionOptions>>().Value;

app.MapDefaultEndpoints();
app.UseCors();
app.MapReverseProxy();
app.MapGet("/healthz", () => "OK");

app.Run();
