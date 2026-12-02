using Microsoft.AspNetCore.Mvc;
using Microsoft.Net.Http.Headers;
using Shouldly;
using System.Net;
using System.Net.Http.Json;

namespace NCafe.Gateway.Tests;

public class CorsTests(FakeUpstreams upstreams) : IClassFixture<FakeUpstreams>
{
    private const string AllowedOrigin = "http://localhost:5173";
    private const string OtherOrigin = "http://evil.test";

    [Fact]
    public async Task Get_FromAllowedOrigin_ReturnsThatOrigin()
    {
        await using var factory = new GatewayWebApplicationFactory(upstreams, AllowedOrigin);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add(HeaderNames.Origin, AllowedOrigin);
        using var response = await client.GetAsync("/admin/products");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Headers.GetValues(HeaderNames.AccessControlAllowOrigin).ShouldBe([AllowedOrigin]);
    }

    [Fact]
    public async Task Get_FromOtherOrigin_ReturnsNoCorsHeaders()
    {
        await using var factory = new GatewayWebApplicationFactory(upstreams, AllowedOrigin);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add(HeaderNames.Origin, OtherOrigin);
        using var response = await client.GetAsync("/admin/products");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Headers.Contains(HeaderNames.AccessControlAllowOrigin).ShouldBeFalse();
    }

    [Theory]
    [InlineData("/admin/products/42", "DELETE", "content-type")]
    [InlineData("/barista/orderHub/negotiate", "POST", "content-type,x-requested-with,x-signalr-user-agent")]
    public async Task Preflight_FromAllowedOrigin_AllowsTheRequest(string path, string method, string headers)
    {
        await using var factory = new GatewayWebApplicationFactory(upstreams, AllowedOrigin);
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Options, path);
        request.Headers.Add(HeaderNames.Origin, AllowedOrigin);
        request.Headers.Add(HeaderNames.AccessControlRequestMethod, method);
        request.Headers.Add(HeaderNames.AccessControlRequestHeaders, headers);
        using var response = await client.SendAsync(request);

        response.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        response.Headers.GetValues(HeaderNames.AccessControlAllowOrigin).ShouldBe([AllowedOrigin]);
        response.Headers.TryGetValues(HeaderNames.AccessControlAllowMethods, out var allowedMethods).ShouldBeTrue();
        allowedMethods!.ShouldContain(method);
        response.Headers.TryGetValues(HeaderNames.AccessControlAllowHeaders, out var allowedHeaders).ShouldBeTrue();
        var headerNames = allowedHeaders!.SelectMany(value => value.Split(',', StringSplitOptions.TrimEntries)).ToArray();
        foreach (var header in headers.Split(','))
        {
            headerNames.ShouldContain(header);
        }
    }

    [Fact]
    public async Task Problem_FromUpstream_ReachesAllowedOriginIntact()
    {
        await using var factory = new GatewayWebApplicationFactory(upstreams, AllowedOrigin);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add(HeaderNames.Origin, AllowedOrigin);
        using var response = await client.GetAsync("/cashier/problem");

        response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (response.Content.Headers.ContentType?.MediaType).ShouldBe("application/problem+json");
        response.Headers.GetValues(HeaderNames.AccessControlAllowOrigin).ShouldBe([AllowedOrigin]);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        problem.ShouldNotBeNull();
        problem.Detail.ShouldBe("Order 'o-1' was already placed.");
    }

    [Theory]
    [InlineData(AllowedOrigin)]
    [InlineData(OtherOrigin)]
    public async Task Get_UpstreamSendsWildcardCors_OnlyGatewayPolicyApplies(string origin)
    {
        await using var factory = new GatewayWebApplicationFactory(upstreams, AllowedOrigin);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add(HeaderNames.Origin, origin);
        using var response = await client.GetAsync("/admin/legacy-cors");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var corsHeaders = response.Headers
            .Where(header => header.Key.StartsWith("Access-Control-", StringComparison.OrdinalIgnoreCase));
        if (origin == AllowedOrigin)
        {
            corsHeaders.Select(header => header.Key).ShouldBe([HeaderNames.AccessControlAllowOrigin]);
            response.Headers.GetValues(HeaderNames.AccessControlAllowOrigin).ShouldBe([AllowedOrigin]);
        }
        else
        {
            corsHeaders.ShouldBeEmpty();
        }
    }
}
