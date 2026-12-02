using System.Reflection;
using System.Runtime.ExceptionServices;
using StackExchange.Redis;

namespace NCafe.Infrastructure.Tests.Fixtures;

// Wraps a real multiplexer. Once armed, the next script evaluation (the projection store's commit) runs for real and
// lands in Redis, and then its caller gets a RedisTimeoutException, as when the reply of a commit is lost. With a
// CheckpointReadGate armed, the next single-field hash read (the store's checkpoint read) waits for the gate's release.
public class LostCommitReplyMultiplexer : DispatchProxy
{
    private IConnectionMultiplexer _inner = null!;
    private LostReplySwitch _switch = null!;
    private CheckpointReadGate? _readGate;

    public static IConnectionMultiplexer Wrap(IConnectionMultiplexer inner, LostReplySwitch lostReply,
        CheckpointReadGate? readGate = null)
    {
        var proxy = Create<IConnectionMultiplexer, LostCommitReplyMultiplexer>();
        var self = (LostCommitReplyMultiplexer)(object)proxy;
        self._inner = inner;
        self._switch = lostReply;
        self._readGate = readGate;
        return proxy;
    }

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        var result = Forward(targetMethod!, _inner, args);
        return targetMethod!.Name == nameof(IConnectionMultiplexer.GetDatabase)
            ? LostCommitReplyDatabase.Wrap((IDatabase)result!, _switch, _readGate)
            : result;
    }

    internal static object? Forward(MethodInfo method, object target, object?[]? args)
    {
        try
        {
            return method.Invoke(target, args);
        }
        catch (TargetInvocationException ex) when (ex.InnerException is not null)
        {
            ExceptionDispatchInfo.Throw(ex.InnerException);
            throw;
        }
    }
}

public class LostCommitReplyDatabase : DispatchProxy
{
    private IDatabase _inner = null!;
    private LostReplySwitch _switch = null!;
    private CheckpointReadGate? _readGate;

    public static IDatabase Wrap(IDatabase inner, LostReplySwitch lostReply, CheckpointReadGate? readGate)
    {
        var proxy = Create<IDatabase, LostCommitReplyDatabase>();
        var self = (LostCommitReplyDatabase)(object)proxy;
        self._inner = inner;
        self._switch = lostReply;
        self._readGate = readGate;
        return proxy;
    }

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        var result = LostCommitReplyMultiplexer.Forward(targetMethod!, _inner, args);
        if (targetMethod!.Name == nameof(IDatabase.HashGetAsync) && args is [_, RedisValue, ..] &&
            _readGate?.TryFire() == true)
        {
            return _readGate.Hold((Task<RedisValue>)result!);
        }

        return targetMethod.Name == nameof(IDatabase.ScriptEvaluateAsync) && _switch.TryFire()
            ? LoseReply((Task<RedisResult>)result!)
            : result;
    }

    private static async Task<RedisResult> LoseReply(Task<RedisResult> commit)
    {
        await commit;
        throw new RedisTimeoutException("Test: the commit ran, but its reply was lost.", CommandStatus.Sent);
    }
}

public sealed class LostReplySwitch
{
    private int _armed;

    public void Arm() => Interlocked.Exchange(ref _armed, 1);

    public bool TryFire() => Interlocked.Exchange(ref _armed, 0) == 1;
}

// Holds one checkpoint read once armed: the read runs in Redis, but its caller gets the reply only after Release.
// ReplyHeld completes only once the read has succeeded, so a failed read never looks like a held one.
public sealed class CheckpointReadGate
{
    private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _armed;

    public TaskCompletionSource ReplyHeld { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public void Arm() => Interlocked.Exchange(ref _armed, 1);

    public void Release() => _release.TrySetResult();

    internal bool TryFire() => Interlocked.Exchange(ref _armed, 0) == 1;

    internal async Task<RedisValue> Hold(Task<RedisValue> read)
    {
        var reply = await read;
        ReplyHeld.TrySetResult();
        await _release.Task;
        return reply;
    }
}
