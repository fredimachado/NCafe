using Shouldly;
using System.Net;
using System.Net.WebSockets;
using System.Text;

namespace NCafe.Gateway.Tests;

public class RoutingTests(FakeUpstreams upstreams) : IClassFixture<FakeUpstreams>
{
    private const string AllowedOrigin = "http://localhost:5173";

    [Theory]
    [InlineData("GET", "/admin/products?page=1", "admin-api GET /products?page=1")]
    [InlineData("DELETE", "/admin/products/42", "admin-api DELETE /products/42")]
    [InlineData("POST", "/cashier/orders/add-item", "cashier-api POST /orders/add-item")]
    [InlineData("GET", "/barista/orders", "barista-api GET /orders")]
    [InlineData("POST", "/barista/orderHub/negotiate?negotiateVersion=1", "barista-api POST /orderHub/negotiate?negotiateVersion=1")]
    public async Task Forward_PathUnderPrefix_ReachesItsServiceWithoutPrefix(string method, string path, string expected)
    {
        await using var factory = new GatewayWebApplicationFactory(upstreams, AllowedOrigin);
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(new HttpMethod(method), path);
        using var response = await client.SendAsync(request);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync()).ShouldBe(expected);
    }

    [Fact]
    public async Task Forward_PathOutsidePrefixes_ReturnsNotFound()
    {
        await using var factory = new GatewayWebApplicationFactory(upstreams, AllowedOrigin);
        using var client = factory.CreateClient();
        using var response = await client.GetAsync("/products");

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task WebSocket_BaristaHubPath_IsProxiedToBarista()
    {
        await using var factory = new GatewayWebApplicationFactory(upstreams, AllowedOrigin);
        factory.UseKestrel(0);
        factory.StartServer();
        var endpoint = new UriBuilder(factory.ClientOptions.BaseAddress)
        {
            Scheme = "ws",
            Path = "/barista/orderHub",
        };

        using var socket = new ClientWebSocket();
        var cancellationToken = CancellationToken.None;
        await socket.ConnectAsync(endpoint.Uri, cancellationToken);
        await socket.SendAsync("ping"u8.ToArray().AsMemory(), WebSocketMessageType.Text, true, cancellationToken);
        var buffer = new byte[128];
        var message = await socket.ReceiveAsync(buffer.AsMemory(), cancellationToken);

        message.MessageType.ShouldBe(WebSocketMessageType.Text);
        message.EndOfMessage.ShouldBeTrue();
        Encoding.UTF8.GetString(buffer, 0, message.Count).ShouldBe("ping");
        await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, null, cancellationToken);
    }
}
