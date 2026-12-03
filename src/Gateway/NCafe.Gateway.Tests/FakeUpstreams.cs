using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using System.Net.WebSockets;

namespace NCafe.Gateway.Tests;

public sealed class FakeUpstreams : IAsyncLifetime
{
    private readonly List<WebApplication> _apps = [];
    private readonly Dictionary<string, string> _addresses = [];

    public IReadOnlyDictionary<string, string> Addresses => _addresses;

    public async Task InitializeAsync()
    {
        foreach (var name in new[] { "admin-api", "cashier-api", "barista-api" })
        {
            var builder = WebApplication.CreateSlimBuilder();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            var app = builder.Build();
            _apps.Add(app);

            app.UseWebSockets();
            app.MapGet("/problem", () => Results.Problem(detail: "Order 'o-1' was already placed.", statusCode: 409));
            app.MapGet("/legacy-cors", (HttpContext context) =>
            {
                context.Response.Headers.AccessControlAllowOrigin = "*";
                context.Response.Headers.AccessControlAllowMethods = "*";
                context.Response.Headers.AccessControlAllowHeaders = "*";
                return "legacy";
            });
            if (name == "barista-api")
            {
                app.MapGet("/connection", (HttpContext context) => context.Connection.Id);
            }

            app.MapFallback("/{**path}", async context =>
            {
                if (name == "barista-api" && context.Request.Path == "/orderHub" && context.WebSockets.IsWebSocketRequest)
                {
                    using var socket = await context.WebSockets.AcceptWebSocketAsync();
                    var buffer = new byte[128];
                    var message = await socket.ReceiveAsync(buffer.AsMemory(), context.RequestAborted);
                    await socket.SendAsync(buffer.AsMemory(0, message.Count), message.MessageType,
                        message.EndOfMessage, context.RequestAborted);
                    await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, null, context.RequestAborted);
                    return;
                }

                var request = context.Request;
                await context.Response.WriteAsync($"{name} {request.Method} {request.Path}{request.QueryString}");
            });

            await app.StartAsync();
            _addresses.Add(name, app.Urls.Single());
        }
    }

    public async Task DisposeAsync()
    {
        foreach (var app in _apps)
        {
            await app.DisposeAsync();
        }
    }
}
