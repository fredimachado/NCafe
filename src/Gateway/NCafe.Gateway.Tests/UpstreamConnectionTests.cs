using Microsoft.Extensions.Options;
using Shouldly;

namespace NCafe.Gateway.Tests;

public class UpstreamConnectionTests(FakeUpstreams upstreams) : IClassFixture<FakeUpstreams>
{
    private const string AllowedOrigin = "http://localhost:5173";

    [Fact]
    public async Task Forward_SequentialRequests_WithZeroPooledLifetime_UseANewUpstreamConnectionEach()
    {
        await using var factory = new GatewayWebApplicationFactory(
            upstreams,
            new Dictionary<string, string?> { ["Upstream:PooledConnectionLifetime"] = "00:00:00" },
            AllowedOrigin);
        using var client = factory.CreateClient();

        var first = await client.GetStringAsync("/barista/connection");
        var second = await client.GetStringAsync("/barista/connection");

        first.ShouldNotBe(second);
    }

    [Fact]
    public async Task Forward_SequentialRequests_ByDefault_ReuseTheUpstreamConnection()
    {
        await using var factory = new GatewayWebApplicationFactory(upstreams, AllowedOrigin);
        using var client = factory.CreateClient();

        var first = await client.GetStringAsync("/barista/connection");
        var second = await client.GetStringAsync("/barista/connection");

        first.ShouldBe(second);
    }

    [Fact]
    public void Startup_NegativePooledConnectionLifetime_Fails()
    {
        using var factory = new GatewayWebApplicationFactory(
            upstreams,
            new Dictionary<string, string?> { ["Upstream:PooledConnectionLifetime"] = "-00:00:01" },
            AllowedOrigin);

        Should.Throw<OptionsValidationException>(() => factory.CreateClient())
            .Message.ShouldContain("Upstream:PooledConnectionLifetime");
    }
}
