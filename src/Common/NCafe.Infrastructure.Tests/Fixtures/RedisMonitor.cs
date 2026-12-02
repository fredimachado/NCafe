using StackExchange.Redis;
using System.Net.Sockets;
using System.Text;

namespace NCafe.Infrastructure.Tests.Fixtures;

// Reads Redis's MONITOR stream over a raw socket: every command any client sends, with that client's address. Lines
// from a script have the address "lua" and follow their EVAL/EVALSHA line. StackExchange.Redis also sends SELECT,
// SCRIPT LOAD, heartbeats and a CLIENT ID in every connection handshake (ServerEndPoint.cs:1066 at 2.13.17), including
// the handshake of a pub/sub connection (flags P in CLIENT LIST); tests filter for the commands they look at.
public sealed class RedisMonitor : IAsyncDisposable
{
    // Only a guard against a hang: every wait ends on an event long before it.
    private static readonly TimeSpan EventDeadline = TimeSpan.FromSeconds(30);

    private readonly TcpClient _socket;
    private readonly StreamReader _reader;
    private readonly IConnectionMultiplexer _admin;
    private readonly List<MonitorLine> _lines = [];
    private readonly Lock _gate = new();
    private readonly Task _readLoop;
    private TaskCompletionSource _changed = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private RedisMonitor(TcpClient socket, StreamReader reader, IConnectionMultiplexer admin)
    {
        _socket = socket;
        _reader = reader;
        _admin = admin;
        _readLoop = Task.Run(ReadLoop);
    }

    public static async Task<RedisMonitor> Start(AppendOnlyRedisFixture redis)
    {
        var socket = new TcpClient();
        await socket.ConnectAsync(redis.Host, redis.Port);
        var stream = socket.GetStream();
        await stream.WriteAsync("MONITOR\r\n"u8.ToArray());
        var reader = new StreamReader(stream, Encoding.UTF8);
        var reply = await reader.ReadLineAsync();
        if (reply != "+OK")
        {
            throw new InvalidOperationException($"MONITOR replied {reply}.");
        }

        var name = $"redis-monitor-{Guid.NewGuid():N}";
        var monitor = new RedisMonitor(socket, reader,
            await ConnectionMultiplexer.ConnectAsync($"{redis.AdminConnectionString},name={name}"));
        // The helper's own pub/sub handshake must not fall inside a window.
        await monitor.WaitForNewPubSubClients(name, 1, []);
        return monitor;
    }

    // The commands Redis received between a start ECHO and an end ECHO, both sent on the helper's own connection; the
    // action runs between them. Both waits are for the echo lines, not for time.
    public async Task<IReadOnlyList<MonitorLine>> Window(Func<Task> action)
    {
        var start = $"window-start-{Guid.NewGuid():N}";
        var end = $"window-end-{Guid.NewGuid():N}";
        await _admin.GetDatabase().ExecuteAsync("ECHO", start);
        var startIndex = await WaitForEcho(start, 0);
        await action();
        await _admin.GetDatabase().ExecuteAsync("ECHO", end);
        var endIndex = await WaitForEcho(end, startIndex);
        lock (_gate)
        {
            return _lines[(startIndex + 1)..endIndex];
        }
    }

    // The clients with this name, from CLIENT LIST.
    public async Task<IReadOnlyList<ClientInfo>> Clients(string name)
    {
        var list = (string)(await _admin.GetDatabase().ExecuteAsync("CLIENT", "LIST"))!;
        return [.. list.Split('\n', StringSplitOptions.RemoveEmptyEntries)
                       .Select(ClientInfo.Parse)
                       .Where(client => client.Name == name)];
    }

    // The addresses of every client in pub/sub mode. A multiplexer's pub/sub connection has the same name as its
    // interactive one and sends its own handshake CLIENT ID, so assertions skip these addresses.
    public async Task<IReadOnlySet<string>> PubSubAddresses()
    {
        var list = (string)(await _admin.GetDatabase().ExecuteAsync("CLIENT", "LIST"))!;
        return list.Split('\n', StringSplitOptions.RemoveEmptyEntries)
                   .Select(ClientInfo.Parse)
                   .Where(client => client.IsPubSub)
                   .Select(client => client.Address)
                   .ToHashSet();
    }

    // Waits until CLIENT LIST shows `count` pub/sub clients with this name that were not in `existing` (clients left by
    // earlier tests on the same container), so the handshakes of the multiplexers created since are done.
    public async Task WaitForNewPubSubClients(string name, int count, IReadOnlyList<ClientInfo> existing)
    {
        var old = existing.Select(client => client.Id).ToHashSet();
        using var deadline = new CancellationTokenSource(EventDeadline);
        while ((await Clients(name)).Count(client => client.IsPubSub && !old.Contains(client.Id)) < count)
        {
            deadline.Token.ThrowIfCancellationRequested();
        }
    }

    private async Task<int> WaitForEcho(string text, int from)
    {
        using var deadline = new CancellationTokenSource(EventDeadline);
        while (true)
        {
            Task changed;
            lock (_gate)
            {
                var index = _lines.FindIndex(from, line => line.Command == "ECHO" && line.Arguments is [var argument] && argument == text);
                if (index >= 0)
                {
                    return index;
                }

                changed = _changed.Task;
            }

            await changed.WaitAsync(deadline.Token);
        }
    }

    private async Task ReadLoop()
    {
        try
        {
            while (await _reader.ReadLineAsync() is { } raw)
            {
                if (MonitorLine.TryParse(raw, out var line))
                {
                    lock (_gate)
                    {
                        _lines.Add(line);
                        _changed.TrySetResult();
                        _changed = new(TaskCreationOptions.RunContinuationsAsynchronously);
                    }
                }
            }
        }
        catch (Exception exception) when (exception is IOException or ObjectDisposedException)
        {
            // DisposeAsync closed the socket.
        }
    }

    public async ValueTask DisposeAsync()
    {
        _socket.Dispose();
        await _readLoop;
        await _admin.DisposeAsync();
    }
}

// One MONITOR line: +<ts> [<db> <address>] "<command>" "<arg>"...
public sealed record MonitorLine(string Address, string Command, IReadOnlyList<string> Arguments)
{
    public bool IsScript => Address == "lua";

    // "CLIENT ID" rather than "CLIENT", so a filter can name the subcommand.
    public string Name => Command == "CLIENT" && Arguments is [var sub, ..] ? $"CLIENT {sub.ToUpperInvariant()}" : Command;

    public static bool TryParse(string raw, out MonitorLine line)
    {
        line = null!;
        var open = raw.IndexOf('[');
        var close = raw.IndexOf(']');
        if (!raw.StartsWith('+') || open < 0 || close < open)
        {
            return false;
        }

        var address = raw[(open + 1)..close].Split(' ', 2)[1];
        var tokens = Unquote(raw[(close + 1)..]);
        if (tokens.Count == 0)
        {
            return false;
        }

        line = new MonitorLine(address, tokens[0].ToUpperInvariant(), tokens[1..]);
        return true;
    }

    // MONITOR quotes every token and escapes \", \\, \n, \r, \t, \a, \b and other bytes as \xNN.
    private static List<string> Unquote(string text)
    {
        var tokens = new List<string>();
        var i = 0;
        while ((i = text.IndexOf('"', i)) >= 0)
        {
            var bytes = new List<byte>();
            i++;
            while (text[i] != '"')
            {
                if (text[i] == '\\' && text[i + 1] == 'x')
                {
                    bytes.Add(Convert.ToByte(text.Substring(i + 2, 2), 16));
                    i += 4;
                }
                else if (text[i] == '\\')
                {
                    bytes.Add(text[i + 1] switch { 'n' => (byte)'\n', 'r' => (byte)'\r', 't' => (byte)'\t', 'a' => 7, 'b' => 8, var c => (byte)c });
                    i += 2;
                }
                else
                {
                    bytes.AddRange(Encoding.UTF8.GetBytes(text[i].ToString()));
                    i++;
                }
            }

            tokens.Add(Encoding.UTF8.GetString([.. bytes]));
            i++;
        }

        return tokens;
    }
}

public sealed record ClientInfo(long Id, string Address, string Name, string Flags)
{
    public bool IsPubSub => Flags.Contains('P');

    public static ClientInfo Parse(string line)
    {
        var fields = line.Trim().Split(' ')
                         .Select(field => field.Split('=', 2))
                         .ToDictionary(pair => pair[0], pair => pair.Length > 1 ? pair[1] : "");
        return new ClientInfo(long.Parse(fields["id"]), fields["addr"], fields["name"], fields["flags"]);
    }
}
