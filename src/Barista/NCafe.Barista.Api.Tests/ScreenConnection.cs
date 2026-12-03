using System.Text.Json;
using System.Threading.Channels;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Shouldly;

namespace NCafe.Barista.Api.Tests;

internal sealed class ScreenConnection : IAsyncDisposable
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);
    private readonly HubConnection _connection;
    private readonly Dictionary<string, Channel<JsonElement>> _messages = new(StringComparer.Ordinal);

    private ScreenConnection(HubConnection connection, string[] methods)
    {
        _connection = connection;
        foreach (var method in methods)
        {
            var channel = Channel.CreateUnbounded<JsonElement>();
            _messages.Add(method, channel);
            connection.On<JsonElement>(method, payload => { channel.Writer.TryWrite(payload); });
        }
    }

    public static async Task<ScreenConnection> Open(WebApplicationFactory<Program> factory, params string[] methods)
    {
        var server = factory.Server;
        var connection = new HubConnectionBuilder()
            .WithUrl(new Uri(server.BaseAddress, "/orderHub"), options =>
            {
                options.HttpMessageHandlerFactory = _ => server.CreateHandler();
                options.Transports = HttpTransportType.LongPolling;
            })
            .Build();

        try
        {
            var screen = new ScreenConnection(connection, methods);
            using var deadline = new CancellationTokenSource(Timeout);
            await connection.StartAsync(deadline.Token);
            // SignalR registers the connection for broadcasts after the handshake, before dispatching invocations.
            // The reply to an unknown method lets the test wait for that registration on the real OrderHub.
            await Should.ThrowAsync<HubException>(() => connection.InvokeAsync("ScreenConnectionReady", deadline.Token));
            return screen;
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
    }

    public Task<JsonElement> Next(string method, Guid id) => Read(method, id);

    public Task<JsonElement> Next(string method) => Read(method, id: null);

    public ValueTask DisposeAsync() => _connection.DisposeAsync();

    private async Task<JsonElement> Read(string method, Guid? id)
    {
        var reader = _messages[method].Reader;
        using var deadline = new CancellationTokenSource(Timeout);
        try
        {
            while (true)
            {
                var payload = await reader.ReadAsync(deadline.Token);
                if (id is null || payload.GetProperty("id").GetGuid() == id)
                {
                    return payload;
                }
            }
        }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested)
        {
            throw new TimeoutException($"The screen did not receive {method} for order {id?.ToString() ?? "(any)"}.");
        }
    }
}
