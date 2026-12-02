using Microsoft.Extensions.Options;
using Shouldly;

namespace NCafe.Gateway.Tests;

public class AllowedOriginsTests(FakeUpstreams upstreams) : IClassFixture<FakeUpstreams>
{
    [Theory]
    [InlineData("")]
    [InlineData("*")]
    [InlineData("http://localhost:5173/")]
    [InlineData("http://localhost:5173/app")]
    [InlineData("localhost:5173")]
    [InlineData("ftp://localhost:5173")]
    [InlineData("http://LOCALHOST:5173")]
    [InlineData("http://user@localhost:5173")]
    [InlineData("http://@localhost:5173")]
    [InlineData("http://éxample.test:5173")]
    public void Startup_InvalidAllowedOrigin_Fails(string origin)
    {
        using var factory = new GatewayWebApplicationFactory(upstreams, origin);

        Should.Throw<OptionsValidationException>(() => factory.CreateClient()).Message.ShouldContain("Cors:AllowedOrigins");
    }

    [Fact]
    public void Startup_NoAllowedOrigins_Fails()
    {
        using var factory = new GatewayWebApplicationFactory(upstreams);

        Should.Throw<OptionsValidationException>(() => factory.CreateClient()).Message.ShouldContain("Cors:AllowedOrigins");
    }
}
