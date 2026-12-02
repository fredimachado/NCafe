using Microsoft.Net.Http.Headers;
using Shouldly;
using System.Net;

namespace NCafe.Barista.Api.Tests;

public class CrossOriginTests(BaristaWebApplicationFactory<Program> factory) : IClassFixture<BaristaWebApplicationFactory<Program>>
{
    private readonly HttpClient _client = factory.CreateClient();

    [Fact]
    public async Task GetOrders_FromAnotherOrigin_HasNoCorsHeaders()
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/orders");
        request.Headers.Add(HeaderNames.Origin, "http://evil.test");
        using var response = await _client.SendAsync(request);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Headers.TryGetValues(HeaderNames.AccessControlAllowOrigin, out var origins);
        origins.ShouldBeNull();
    }
}
