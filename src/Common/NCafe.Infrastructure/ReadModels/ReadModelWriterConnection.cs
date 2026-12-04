using StackExchange.Redis;

namespace NCafe.Infrastructure.ReadModels;

// The writer's own connection. WAITAOF blocks the connection that sends it until the next fsync (about 1 s with
// appendfsync everysec); on the shared multiplexer every read would wait behind it.
internal sealed class ReadModelWriterConnection(string connectionString) : IDisposable
{
    public const string ClientName = "ncafe-read-model-writer";

    // AbortOnConnectFail=false: Connect returns while Redis is down and reconnects in the background; commands fail
    // (transient) until then, so a Redis outage never stops the service from starting.
    private readonly Lazy<ConnectionMultiplexer> _connection = new(() =>
    {
        var options = ConfigurationOptions.Parse(connectionString);
        options.AbortOnConnectFail = false;
        options.ClientName = ClientName;
        return ConnectionMultiplexer.Connect(options);
    });

    public IDatabase Database => _connection.Value.GetDatabase();

    // Marks the socket an attempt runs on. Taken before the attempt's first command: the socket count, then CLIENT ID.
    public async Task<ConnectionMark> MarkBefore()
    {
        EnsureOneStandaloneEndpoint();
        var sockets = Sockets;
        return new ConnectionMark(await ClientId(), sockets);
    }

    // Taken after the attempt's last command: CLIENT ID, then the socket count.
    public async Task<ConnectionMark> MarkAfter()
    {
        var clientId = await ClientId();
        EnsureOneStandaloneEndpoint();
        return new ConnectionMark(clientId, Sockets);
    }

    // The mark proof holds only for one standalone endpoint. With several endpoints (a list, or a cluster discovered
    // from one seed), keyed writes and keyless CLIENT ID/WAITAOF can go to different servers. Checked at both marks:
    // it is a local read, and it sees endpoints discovered after connect. ArgumentException is permanent in
    // MessageFailureClassifier, so the message is dead-lettered at once with this reason in the log; after fixing the
    // connection string, move it back with the shovel in
    // https://fredimachado.github.io/NCafe/operations/dead-letters. A disconnected or never-connected standalone server
    // still reports Standalone, so a Redis outage stays a transient failure.
    private void EnsureOneStandaloneEndpoint()
    {
        var endpoints = _connection.Value.GetEndPoints();
        if (endpoints.Length != 1 || _connection.Value.GetServer(endpoints[0]).ServerType != ServerType.Standalone)
        {
            throw new ArgumentException(
                $"The read-model writer needs exactly one standalone Redis endpoint; it has {endpoints.Length}.",
                nameof(connectionString));
        }
    }

    // Sockets this multiplexer has opened, reconnects included (only grows in this process).
    private long Sockets => _connection.Value.GetCounters().Interactive.SocketCount;

    // The Redis client id of the socket that runs the command. New per socket, but numbering restarts with Redis.
    private async Task<long> ClientId() =>
        (long)await Database.ExecuteAsync("CLIENT", ["ID"], CommandFlags.DemandMaster);

    public void Dispose()
    {
        if (_connection.IsValueCreated)
        {
            _connection.Value.Dispose();
        }
    }
}

// The same mark before and after an attempt means every command of the attempt ran on one socket.
internal readonly record struct ConnectionMark(long ClientId, long Sockets);
