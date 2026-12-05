using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NCafe.Infrastructure.Tests.Fixtures;
using Shouldly;

namespace NCafe.Infrastructure.Tests.SignalR;

public class RedisBackplaneTests(RedisFixture redis) : IClassFixture<RedisFixture>
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    [Fact]
    public async Task MessageSentOnOneInstance_ReachesAClientOfTheOther()
    {
        var prefix = $"t-{Guid.NewGuid():N}";
        await using var sender = CreateHost(prefix);
        await using var receiver = CreateHost(prefix);
        await sender.StartAsync();
        await receiver.StartAsync();

        var hubUrl = new Uri(new Uri(receiver.Urls.Single()), "/hub");
        await using var client = new HubConnectionBuilder()
            .WithUrl(hubUrl, options =>
            {
                options.SkipNegotiation = true;
                options.Transports = HttpTransportType.WebSockets;
            })
            .Build();
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var ping = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var readyHandler = client.On("Ready", () => { ready.TrySetResult(); });
        using var pingHandler = client.On<string>("Ping", id => { ping.TrySetResult(id); });

        await client.StartAsync();
        await ready.Task.WaitAsync(Timeout);

        var id = Guid.NewGuid().ToString("N");
        await sender.Services.GetRequiredService<IHubContext<BackplaneTestHub>>()
            .Clients.All.SendAsync("Ping", id);

        (await ping.Task.WaitAsync(Timeout)).ShouldBe(id);
    }

    [Fact]
    public void MissingConnectionString_FailsRegistration()
    {
        var signalR = new ServiceCollection().AddSignalR();
        var configuration = new ConfigurationBuilder().Build();

        var exception = Should.Throw<InvalidOperationException>(
            () => signalR.AddRedisBackplane(configuration, "redis", "barista"));

        exception.Message.ShouldContain("ConnectionStrings:redis");
    }

    private WebApplication CreateHost(string prefix)
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            // Disposing the host unsubscribes synchronously, which can take more than a second on a busy CI runner.
            ["ConnectionStrings:redis"] = redis.DefaultTimeoutsConnectionString,
        });
        builder.Services.AddSignalR().AddRedisBackplane(builder.Configuration, "redis", prefix);

        var app = builder.Build();
        app.MapHub<BackplaneTestHub>("/hub");
        return app;
    }
}

internal sealed class BackplaneTestHub : Hub
{
    public override Task OnConnectedAsync() => Clients.Caller.SendAsync("Ready");
}
