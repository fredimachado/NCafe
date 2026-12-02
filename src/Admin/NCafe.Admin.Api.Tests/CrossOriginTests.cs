using Microsoft.Net.Http.Headers;
using Shouldly;
using System.Net;

namespace NCafe.Admin.Api.Tests;

public class CrossOriginTests(AdminWebApplicationFactory<Program> factory) : IClassFixture<AdminWebApplicationFactory<Program>>
{
    private readonly HttpClient _client = factory.CreateClient();

    [Fact]
    public async Task GetProducts_FromAnotherOrigin_HasNoCorsHeaders()
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/products");
        request.Headers.Add(HeaderNames.Origin, "http://evil.test");
        using var response = await _client.SendAsync(request);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Headers.TryGetValues(HeaderNames.AccessControlAllowOrigin, out var origins);
        origins.ShouldBeNull();
    }
}
