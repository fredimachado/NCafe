using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;

namespace NCafe.Gateway.Tests;

public sealed class GatewayWebApplicationFactory(FakeUpstreams upstreams, params string[] allowedOrigins)
    : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Tests");
        builder.ConfigureAppConfiguration((_, configuration) =>
        {
            var values = upstreams.Addresses.ToDictionary(
                upstream => $"services:{upstream.Key}:http:0", upstream => (string?)upstream.Value);
            for (var i = 0; i < allowedOrigins.Length; i++)
            {
                values.Add($"Cors:AllowedOrigins:{i}", allowedOrigins[i]);
            }

            configuration.AddInMemoryCollection(values);
        });
    }
}
