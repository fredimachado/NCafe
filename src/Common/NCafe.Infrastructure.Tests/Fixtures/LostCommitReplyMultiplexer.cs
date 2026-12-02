using System.Reflection;
using System.Runtime.ExceptionServices;
using StackExchange.Redis;

namespace NCafe.Infrastructure.Tests.Fixtures;

// Wraps a real multiplexer. Once armed, the next script evaluation (the projection store's commit) runs for real and
// lands in Redis, and then its caller gets a RedisTimeoutException, as when the reply of a commit is lost.
public class LostCommitReplyMultiplexer : DispatchProxy
{
    private IConnectionMultiplexer _inner = null!;
    private LostReplySwitch _switch = null!;

    public static IConnectionMultiplexer Wrap(IConnectionMultiplexer inner, LostReplySwitch lostReply)
    {
        var proxy = Create<IConnectionMultiplexer, LostCommitReplyMultiplexer>();
        var self = (LostCommitReplyMultiplexer)(object)proxy;
        self._inner = inner;
        self._switch = lostReply;
        return proxy;
    }

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        var result = Forward(targetMethod!, _inner, args);
        return targetMethod!.Name == nameof(IConnectionMultiplexer.GetDatabase)
            ? LostCommitReplyDatabase.Wrap((IDatabase)result!, _switch)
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

    public static IDatabase Wrap(IDatabase inner, LostReplySwitch lostReply)
    {
        var proxy = Create<IDatabase, LostCommitReplyDatabase>();
        var self = (LostCommitReplyDatabase)(object)proxy;
        self._inner = inner;
        self._switch = lostReply;
        return proxy;
    }

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        var result = LostCommitReplyMultiplexer.Forward(targetMethod!, _inner, args);
        return targetMethod!.Name == nameof(IDatabase.ScriptEvaluateAsync) && _switch.TryFire()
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
