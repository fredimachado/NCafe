using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;

namespace NCafe.Gateway.Tests;

public sealed class GatewayWebApplicationFactory : WebApplicationFactory<Program>
{
    private readonly FakeUpstreams _upstreams;
    private readonly string[] _allowedOrigins;
    private readonly IReadOnlyDictionary<string, string?> _settings;

    public GatewayWebApplicationFactory(FakeUpstreams upstreams, params string[] allowedOrigins)
        : this(upstreams, settings: null, allowedOrigins)
    {
    }

    public GatewayWebApplicationFactory(
        FakeUpstreams upstreams,
        IReadOnlyDictionary<string, string?>? settings,
        params string[] allowedOrigins)
    {
        _upstreams = upstreams;
        _settings = settings ?? new Dictionary<string, string?>();
        _allowedOrigins = allowedOrigins;
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Tests");
        builder.ConfigureAppConfiguration((_, configuration) =>
        {
            var values = _upstreams.Addresses.ToDictionary(
                upstream => $"services:{upstream.Key}:http:0", upstream => (string?)upstream.Value);
            for (var i = 0; i < _allowedOrigins.Length; i++)
            {
                values.Add($"Cors:AllowedOrigins:{i}", _allowedOrigins[i]);
            }

            foreach (var setting in _settings)
            {
                values[setting.Key] = setting.Value;
            }

            configuration.AddInMemoryCollection(values);
        });
    }
}
