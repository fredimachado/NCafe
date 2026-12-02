using Grpc.Core;
using KurrentDB.Client;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NCafe.Core.Domain;
using NCafe.Core.Projections;
using NCafe.Core.ReadModels;
using NCafe.Infrastructure.EventStore;
using NCafe.Infrastructure.ReadModels;
using NCafe.Infrastructure.Tests.Fixtures;
using NCafe.Infrastructure.Tests.ReadModels;
using Shouldly;
using StackExchange.Redis;

namespace NCafe.Infrastructure.Tests.EventStore;

// All tests share the '$ce-widget' stream of one KurrentDB container. Each uses its own key prefix, so it replays the
// earlier tests' widgets into its own read side; handlers react only to the ids the test created.
public sealed class EventStoreProjectionServiceTests(KurrentDbFixture eventStore, RedisFixture redis)
    : IClassFixture<KurrentDbFixture>, IClassFixture<RedisFixture>
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);
    private const string ReadSideChanged = "The read side changed under it";

    // Task.Delay can end up to one OS timer tick (about 15.6 ms on Windows) before the high-resolution clock says
    // the delay has passed, so a measured backoff is compared with the configured one less this slack.
    private static readonly TimeSpan TimerSlack = TimeSpan.FromMilliseconds(20);

    private readonly string _keyPrefix = $"t-{Guid.NewGuid():N}";

    [Fact]
    public async Task Restart_KeepsReadModelsAndResumesAfterCheckpoint()
    {
        var widget = Created();
        ulong firstCheckpoint;
        await using (var first = await StartProjection(_keyPrefix))
        {
            await Append(widget, Incremented(widget.Id), Incremented(widget.Id));
            var sentinel = Created();
            await Append(sentinel);
            await first.Log.Committed(sentinel.Id);
            await first.StopAsync();
            firstCheckpoint = (await first.Store.GetCheckpoint()).ShouldNotBeNull();
        }

        await using var second = await StartProjection(_keyPrefix);
        var secondSentinel = Created();
        await Append(Incremented(widget.Id), secondSentinel);
        await second.Log.Committed(secondSentinel.Id);

        (await second.Repository.GetById(widget.Id)).ShouldNotBeNull().Count.ShouldBe(3);
        var received = second.Log.ReceivedFrom(0);
        received.Count.ShouldBe(2);
        received.ShouldAllBe(entry => entry.Position > firstCheckpoint);
    }

    [Fact]
    public async Task ReadModel_CarriesTheRevisionOfTheLastEventItApplied()
    {
        var widget = Created();
        var createdOnly = Created();
        var sentinel = Created();
        await using var run = await StartProjection(_keyPrefix);

        await Append(widget, Incremented(widget.Id), createdOnly, Incremented(widget.Id), sentinel);
        await run.Log.Committed(sentinel.Id);

        (await run.Repository.GetById(widget.Id)).ShouldNotBeNull().Version.ShouldBe(2);
        (await run.Repository.GetById(createdOnly.Id)).ShouldNotBeNull().Version.ShouldBe(0);
    }

    [Fact]
    public async Task TwoInstances_ApplyEachEventOnce()
    {
        var widget = Created();
        var first = Incremented(widget.Id);
        var second = Incremented(widget.Id);
        var sentinel = Created();
        var gates = new Gates();
        var releaseA = gates.Create();
        var bReadFirst = gates.Create();
        var releaseB = gates.Create();
        var bReleased = gates.Create();
        var bCalls = 0;

        // A holds the first increment until B has read the widget for it, so both read it at the same checkpoint.
        await using var a = await StartProjection(_keyPrefix, onIncrement: increment =>
        {
            if (increment.IncrementId == first.IncrementId)
            {
                gates.Wait(releaseA);
            }
        });
        await Append(widget, first, second, sentinel);
        await using var b = await StartProjection(_keyPrefix, onIncrement: increment =>
        {
            if (increment.IncrementId == first.IncrementId && Interlocked.Increment(ref bCalls) == 1)
            {
                bReadFirst.TrySetResult();
                gates.Wait(releaseB);
                bReleased.TrySetResult();
            }
        });

        try
        {
            await bReadFirst.Task.WaitAsync(Timeout);
            releaseA.TrySetResult();
            await a.Log.Committed(sentinel.Id);
            bReleased.Task.IsCompleted.ShouldBeFalse("B must still hold its read while A commits.");
            await a.StopAsync();
            releaseB.TrySetResult();
            var secondSentinel = Created();
            await Append(secondSentinel);
            var committed = await b.Log.Committed(secondSentinel.Id);
            await b.StopAsync();

            (await b.Repository.GetById(widget.Id)).ShouldNotBeNull().Count.ShouldBe(2);
            (await b.Store.GetCheckpoint()).ShouldBe(committed.Position);
            gates.TimedOut.ShouldBe(0);
        }
        finally
        {
            gates.ReleaseAll();
        }
    }

    [Fact]
    public async Task HandlerFailsOnce_EventIsRetriedAfterBackoff()
    {
        var a = Created();
        var b = Created();
        var sentinel = Created();
        var failure = new InvalidOperationException("The handler fails once.");
        var bCalls = 0;
        await using var run = await StartProjection(_keyPrefix, onCreate: created =>
        {
            if (created.Id == b.Id && Interlocked.Increment(ref bCalls) == 1)
            {
                throw failure;
            }
        });

        await Append(a, b, sentinel);
        await run.Log.Committed(sentinel.Id);

        (await run.Repository.GetById(b.Id)).ShouldNotBeNull();
        bCalls.ShouldBe(2);
        run.Log.Entries.ShouldContain(entry => entry.Level == LogLevel.Error && ReferenceEquals(entry.Exception, failure));
    }

    [Fact]
    public async Task HandlerKeepsFailing_CheckpointStaysBeforeTheEvent()
    {
        var a = Created();
        var b = Created();
        var c = Created();
        var bCalls = 0;
        var cCalls = 0;
        var secondAttempt = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thirdAttempt = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var run = await StartProjection(_keyPrefix, onCreate: created =>
        {
            if (created.Id == c.Id)
            {
                Interlocked.Increment(ref cCalls);
            }

            if (created.Id == b.Id)
            {
                var attempt = Interlocked.Increment(ref bCalls);
                if (attempt == 2)
                {
                    secondAttempt.TrySetResult();
                }

                if (attempt == 3)
                {
                    thirdAttempt.TrySetResult();
                }

                throw new InvalidOperationException("The handler always fails.");
            }
        });

        await Append(a);
        var committedA = await run.Log.Committed(a.Id);
        await Append(b, c);
        await secondAttempt.Task.WaitAsync(Timeout);
        var afterSecond = await run.Store.GetCheckpoint();
        await thirdAttempt.Task.WaitAsync(Timeout);
        var afterThird = await run.Store.GetCheckpoint();

        afterSecond.ShouldBe(committedA.Position);
        afterThird.ShouldBe(committedA.Position);
        (await run.Repository.GetById(a.Id)).ShouldNotBeNull();
        (await run.Repository.GetById(b.Id)).ShouldBeNull();
        (await run.Repository.GetById(c.Id)).ShouldBeNull();
        cCalls.ShouldBe(0);
        await run.StopAsync();
    }

    [Fact]
    public async Task EventStoreConnectionDrops_ProjectionResubscribes()
    {
        var a = Created();
        var b = Created();
        var sentinel = Created();
        var aCalls = 0;
        await using var run = await StartProjection(_keyPrefix, onCreate: created =>
        {
            if (created.Id == a.Id)
            {
                Interlocked.Increment(ref aCalls);
            }
        });
        await Append(a);
        await run.Log.Committed(a.Id);

        try
        {
            await eventStore.PauseAsync();
            await run.Log.ErrorWith<RpcException>();
        }
        finally
        {
            await eventStore.UnpauseAsync();
        }

        await Append(b, sentinel);
        await run.Log.Committed(sentinel.Id);

        (await run.Repository.GetById(a.Id)).ShouldNotBeNull();
        (await run.Repository.GetById(b.Id)).ShouldNotBeNull();
        aCalls.ShouldBe(1);
    }

    [Fact]
    public async Task Cancellation_EndsRunWithoutResubscribing()
    {
        var sentinel = Created();
        await using var run = await StartProjection(_keyPrefix);
        await Append(sentinel);
        await run.Log.Committed(sentinel.Id);
        var beforeStop = run.Log.Count;

        await run.StopAsync();

        run.Run.IsCompletedSuccessfully.ShouldBeTrue();
        run.Log.Entries.Skip(beforeStop).ShouldNotContain(entry => entry.Level == LogLevel.Error);
    }

    [Theory]
    [InlineData("00:00:00", "00:00:01")]
    [InlineData("00:00:02", "00:00:01")]
    [InlineData("00:00:01", "00:10:00")]
    public async Task InvalidResubscribeSettings_StopStartup(string initialDelay, string maxDelay)
    {
        using var host = BuildHost(_keyPrefix, new ProjectionLog(), initialDelay, maxDelay);

        await Should.ThrowAsync<OptionsValidationException>(() => host.StartAsync());
    }

    [Fact]
    public async Task RedisTimeout_IsLoggedAndBackedOff()
    {
        var a = Created();
        var b = Created();
        var sentinel = Created();
        var bCalls = 0;
        await using var run = await StartProjection(_keyPrefix, initialDelay: "00:00:03", maxDelay: "00:00:03",
            onCreate: created =>
            {
                if (created.Id == b.Id)
                {
                    Interlocked.Increment(ref bCalls);
                }
            });
        await Append(a);
        await run.Log.Committed(a.Id);

        ProjectionLog.Entry firstError;
        ProjectionLog.Entry secondError;
        int handlerCalls;
        int errors;
        try
        {
            await redis.PauseAsync();
            await Append(b);
            // The first failure is B's commit: a Redis failure inside the projection reaches Run, never a retry.
            firstError = await run.Log.Error(1);
            secondError = await run.Log.Nth(2, IsRedisFailure);
            handlerCalls = Volatile.Read(ref bCalls);
            errors = run.Log.ErrorCount;
        }
        finally
        {
            await redis.UnpauseAsync();
        }

        await Append(sentinel);
        var committed = await run.Log.Committed(sentinel.Id);

        IsRedisFailure(firstError).ShouldBeTrue();
        TimeProvider.System.GetElapsedTime(firstError.Timestamp, secondError.Timestamp)
            .ShouldBeGreaterThanOrEqualTo(TimeSpan.FromSeconds(3) - TimerSlack);
        handlerCalls.ShouldBeLessThanOrEqualTo(errors);
        (await run.Repository.GetById(b.Id)).ShouldNotBeNull();
        (await run.Store.GetCheckpoint()).ShouldBe(committed.Position);

        static bool IsRedisFailure(ProjectionLog.Entry entry) =>
            entry.Level == LogLevel.Error && entry.Exception is RedisTimeoutException or RedisConnectionException;
    }

    [Fact]
    public async Task ReadSideDeletedWhileIdle_IsRebuilt()
    {
        var a = Created();
        var b = Created();
        var c = Created();
        var firstSentinel = Created();
        var secondSentinel = Created();
        await using var run = await StartProjection(_keyPrefix);
        await Append(a, b, firstSentinel);
        await run.Log.Committed(firstSentinel.Id);

        await using (var connection = await redis.ConnectAsync())
        {
            await connection.GetDatabase().KeyDeleteAsync(ReadModelKeys.For<Widget>(_keyPrefix));
        }

        await Append(c, secondSentinel);
        var committed = await run.Log.Committed(secondSentinel.Id);

        (await run.Repository.GetById(a.Id)).ShouldNotBeNull();
        (await run.Repository.GetById(b.Id)).ShouldNotBeNull();
        (await run.Repository.GetById(c.Id)).ShouldNotBeNull();
        (await run.Store.GetCheckpoint()).ShouldBe(committed.Position);
        run.Log.Entries.ShouldContain(entry => entry.Level == LogLevel.Error && IsReadSideChanged(entry));
    }

    [Fact]
    public async Task ReadSideDeletedAfterAdoptingAnotherInstancesCheckpoint_IsRebuilt()
    {
        var widget = Created();
        var increment = Incremented(widget.Id);
        var later = Created();
        var sentinel = Created();
        var gates = new Gates();
        var releaseA = gates.Create();
        var bRead = gates.Create();
        var releaseB = gates.Create();
        var bAdopted = gates.Create();
        var releaseAdopted = gates.Create();
        var bCalls = 0;

        await using var a = await StartProjection(_keyPrefix, onIncrement: incremented =>
        {
            if (incremented.IncrementId == increment.IncrementId)
            {
                gates.Wait(releaseA);
            }
        });
        await Append(widget, increment, later, sentinel);
        await using var b = await StartProjection(_keyPrefix, onIncrement: incremented =>
        {
            if (incremented.IncrementId == increment.IncrementId && Interlocked.Increment(ref bCalls) == 1)
            {
                bRead.TrySetResult();
                gates.Wait(releaseB);
            }
        });

        try
        {
            await bRead.Task.WaitAsync(Timeout);
            var incrementPosition = b.Log.ReceivedFrom(0).Last().Position;
            // B's commit of the increment finds A's checkpoint ahead and adopts it. Hold B at its next delivery.
            b.Log.OnEntry = entry =>
            {
                if (entry.Template.StartsWith("Received ", StringComparison.Ordinal) && entry.Position > incrementPosition &&
                    bAdopted.TrySetResult())
                {
                    gates.Wait(releaseAdopted);
                }
            };
            releaseA.TrySetResult();
            var aCommitted = await a.Log.Committed(sentinel.Id);
            await a.StopAsync();
            releaseB.TrySetResult();
            await bAdopted.Task.WaitAsync(Timeout);
            await using (var connection = await redis.ConnectAsync())
            {
                await connection.GetDatabase().KeyDeleteAsync(ReadModelKeys.For<Widget>(_keyPrefix));
            }

            releaseAdopted.TrySetResult();
            var rebuilt = await b.Log.Committed(sentinel.Id);
            await b.StopAsync();

            rebuilt.Position.ShouldBe(aCommitted.Position);
            (await b.Repository.GetById(widget.Id)).ShouldNotBeNull().Count.ShouldBe(1);
            (await b.Repository.GetById(later.Id)).ShouldNotBeNull();
            (await b.Store.GetCheckpoint()).ShouldBe(rebuilt.Position);
            b.Log.Entries.ShouldContain(entry => entry.Level == LogLevel.Error && IsReadSideChanged(entry));
            gates.TimedOut.ShouldBe(0);
        }
        finally
        {
            gates.ReleaseAll();
        }
    }

    [Fact]
    public async Task UpdateReadsOnlyAtTheKnownCheckpoint()
    {
        var widget = Created();
        var first = Incremented(widget.Id);
        var second = Incremented(widget.Id);
        var firstSentinel = Created();
        var secondSentinel = Created();
        var secondApplying = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseSecond = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondCalls = 0;
        await using var run = await StartProjection(_keyPrefix, onIncrement: increment =>
        {
            if (increment.IncrementId == second.IncrementId && Interlocked.Increment(ref secondCalls) == 1)
            {
                secondApplying.TrySetResult();
                releaseSecond.Task.Wait(Timeout);
            }
        });
        await Append(widget);
        var createdAt = (await run.Log.Committed(widget.Id)).Position;
        await Append(first, firstSentinel);
        await run.Log.Committed(firstSentinel.Id);

        await using var connection = await redis.ConnectAsync();
        var database = connection.GetDatabase();
        var key = ReadModelKeys.For<Widget>(_keyPrefix);
        var snapshot = await database.HashGetAllAsync(key);
        // Roll the read side back to its state right after the widget was created.
        await database.KeyDeleteAsync(key);
        await database.HashSetAsync(key,
        [
            new HashEntry(widget.Id.ToString(), ReadModelJson.Serialize(new Widget { Id = widget.Id, Name = widget.Name })),
            new HashEntry(ReadModelKeys.CheckpointField, createdAt),
        ]);
        var mark = run.Log.Count;
        var mismatch = run.Log.WaitFor(entry => entry.Index >= mark && entry.Level == LogLevel.Error && IsReadSideChanged(entry));

        await Append(second);
        var firstToHappen = await Task.WhenAny(secondApplying.Task, mismatch).WaitAsync(Timeout);
        if (firstToHappen == secondApplying.Task)
        {
            // The update read the rolled-back model; restore the read side before its commit compares.
            await database.KeyDeleteAsync(key);
            await database.HashSetAsync(key, snapshot);
        }

        releaseSecond.TrySetResult();
        await Append(secondSentinel);
        var committed = await run.Log.Committed(secondSentinel.Id);

        (await run.Repository.GetById(widget.Id)).ShouldNotBeNull().Count.ShouldBe(2);
        (await run.Store.GetCheckpoint()).ShouldBe(committed.Position);
    }

    [Fact]
    public async Task CommitThatLandedAnyway_IsSkippedNotReapplied()
    {
        var widget = Created();
        var firstSentinel = Created();
        var increment = Incremented(widget.Id);
        var secondSentinel = Created();
        var applying = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        await using var run = await StartProjection(_keyPrefix, onIncrement: incremented =>
        {
            if (incremented.IncrementId == increment.IncrementId && Interlocked.Increment(ref calls) == 1)
            {
                applying.TrySetResult();
                release.Task.Wait(Timeout);
            }
        });
        await Append(widget, firstSentinel);
        var known = (await run.Log.Committed(firstSentinel.Id)).Position;
        var mark = run.Log.Count;

        await Append(increment);
        await applying.Task.WaitAsync(Timeout);
        var position = run.Log.ReceivedFrom(mark).Last(entry => entry.EventType == nameof(WidgetIncremented)).Position;
        // Stands in for this projection's own commit of the increment, whose reply was lost.
        var stored = (await run.Repository.GetById(widget.Id)).ShouldNotBeNull();
        stored.Count++;
        (await run.Store.TryCommit(stored, position, known)).ShouldBeOfType<CommitResult.Committed>();
        release.TrySetResult();
        await Append(secondSentinel);
        var committed = await run.Log.Committed(secondSentinel.Id);

        (await run.Repository.GetById(widget.Id)).ShouldNotBeNull().Count.ShouldBe(1);
        (await run.Store.GetCheckpoint()).ShouldBe(committed.Position);
        run.Log.Entries.ShouldNotContain(entry => entry.Level == LogLevel.Error);
        run.Log.Entries.ShouldNotContain(entry => entry.Template.StartsWith("Committed ", StringComparison.Ordinal) &&
                                                  Equals(entry["ReadModelId"], widget.Id) && entry.Position == position);
    }

    [Fact]
    public async Task CommitTimeoutAfterItLanded_IsResolvedByResubscribeNotRetried()
    {
        var widget = Created();
        var firstSentinel = Created();
        var increment = Incremented(widget.Id);
        var secondSentinel = Created();
        var lostReply = new LostReplySwitch();
        await using var run = await StartProjection(_keyPrefix, initialDelay: "00:00:01", maxDelay: "00:00:01",
            lostReply: lostReply);
        await Append(widget, firstSentinel);
        await run.Log.Committed(firstSentinel.Id);
        var mark = run.Log.Count;

        lostReply.Arm();
        await Append(increment);
        var error = await run.Log.ErrorWith<RedisTimeoutException>();
        var resubscribed = await run.Log.SubscribedAfter(error);
        var position = run.Log.ReceivedFrom(mark).Last(entry => entry.EventType == nameof(WidgetIncremented)).Position;
        await Append(Incremented(widget.Id), secondSentinel);
        var committed = await run.Log.Committed(secondSentinel.Id);

        resubscribed["Checkpoint"].ShouldBe(position);
        TimeProvider.System.GetElapsedTime(error.Timestamp, resubscribed.Timestamp)
            .ShouldBeGreaterThanOrEqualTo(TimeSpan.FromSeconds(1) - TimerSlack);
        (await run.Repository.GetById(widget.Id)).ShouldNotBeNull().Count.ShouldBe(2);
        (await run.Store.GetCheckpoint()).ShouldBe(committed.Position);
    }

    [Fact]
    public async Task CancelledDuringCheckpointRead_DoesNotSubscribe()
    {
        var a = Created();
        var b = Created();
        var readGate = new CheckpointReadGate();
        var bCalls = 0;
        await using var run = await StartProjection(_keyPrefix, readGate: readGate, onCreate: created =>
        {
            if (created.Id == b.Id && Interlocked.Increment(ref bCalls) == 1)
            {
                // The retry after this failure reads the checkpoint through the gate.
                readGate.Arm();
                throw new InvalidOperationException("The handler fails once.");
            }
        });

        try
        {
            await Append(a);
            await run.Log.Committed(a.Id);
            await Append(b);
            await readGate.ReplyHeld.Task.WaitAsync(Timeout);
            var mark = run.Log.Count;
            await run.CancelAsync();
            readGate.Release();
            await run.Run.WaitAsync(Timeout);

            run.Run.IsCompletedSuccessfully.ShouldBeTrue();
            // Subscribing is logged right before SubscribeToStream; no entry at all means no subscription either.
            run.Log.Entries.Skip(mark).Select(entry => entry.Message).ShouldBeEmpty();
        }
        finally
        {
            readGate.Release();
        }
    }

    private static bool IsReadSideChanged(ProjectionLog.Entry entry) =>
        entry.Exception?.Message.Contains(ReadSideChanged, StringComparison.Ordinal) == true;

    private static WidgetCreated Created() => new() { Id = Guid.NewGuid(), Name = "widget" };

    private static WidgetIncremented Incremented(Guid widgetId) => new() { Id = widgetId, IncrementId = Guid.NewGuid() };

    private async Task Append(params Event[] events)
    {
        foreach (var @event in events)
        {
            await eventStore.Client.AppendToStreamAsync($"widget-{@event.Id:N}", StreamState.Any, [@event.AsEventData()]);
        }
    }

    private async Task<ProjectionRun> StartProjection(
        string keyPrefix, Action<WidgetCreated>? onCreate = null, Action<WidgetIncremented>? onIncrement = null,
        string initialDelay = "00:00:00.050", string maxDelay = "00:00:00.200", LostReplySwitch? lostReply = null,
        CheckpointReadGate? readGate = null)
    {
        var log = new ProjectionLog();
        var host = BuildHost(keyPrefix, log, initialDelay, maxDelay, lostReply, readGate);
        await host.StartAsync();
        var projection = host.Services.GetRequiredService<IProjectionService<Widget>>();
        projection.OnCreate<WidgetCreated>(created =>
        {
            onCreate?.Invoke(created);
            return new Widget { Id = created.Id, Name = created.Name };
        });
        projection.OnUpdate<WidgetIncremented>(
            incremented => incremented.Id,
            (incremented, widget) =>
            {
                onIncrement?.Invoke(incremented);
                widget.Count++;
            });
        var stopping = new CancellationTokenSource();
        var run = Task.Run(() => projection.Run(stopping.Token));
        return new ProjectionRun(host, log, stopping, run);
    }

    private IHost BuildHost(string keyPrefix, ProjectionLog log, string initialDelay, string maxDelay,
        LostReplySwitch? lostReply = null, CheckpointReadGate? readGate = null)
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Configuration.Sources.Clear();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:eventstore"] = eventStore.ConnectionString,
            ["ConnectionStrings:redis"] = redis.ConnectionString,
            ["EventStore:EnableProjections"] = "true",
            ["EventStore:Resubscribe:InitialDelay"] = initialDelay,
            ["EventStore:Resubscribe:MaxDelay"] = maxDelay,
            ["ReadModels:KeyPrefix"] = keyPrefix,
        });
        builder.AddEventStore("eventstore");
        builder.AddRedisReadModels("redis");
        builder.Services.AddEventStoreProjectionService<Widget>(builder.Configuration);
        builder.Services.AddSingleton<ILogger<EventStoreProjectionService<Widget>>>(log);
        if (lostReply is not null || readGate is not null)
        {
            builder.Services.AddSingleton(_ =>
                LostCommitReplyMultiplexer.Wrap(ConnectionMultiplexer.Connect(redis.ConnectionString),
                    lostReply ?? new LostReplySwitch(), readGate));
        }

        return builder.Build();
    }

    // Gates that a handler blocks a projection on. A handler that throws only makes the projection retry, so Wait counts
    // a timeout instead and the test asserts TimedOut is zero. ReleaseAll, in cleanup, unblocks every handler.
    private sealed class Gates
    {
        private readonly List<TaskCompletionSource> _all = [];
        private int _timedOut;

        public int TimedOut => Volatile.Read(ref _timedOut);

        public TaskCompletionSource Create()
        {
            var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            lock (_all)
            {
                _all.Add(gate);
            }

            return gate;
        }

        public void Wait(TaskCompletionSource gate)
        {
            if (!gate.Task.Wait(Timeout))
            {
                Interlocked.Increment(ref _timedOut);
            }
        }

        public void ReleaseAll()
        {
            lock (_all)
            {
                _all.ForEach(gate => gate.TrySetResult());
            }
        }
    }

    private sealed class ProjectionRun(IHost host, ProjectionLog log, CancellationTokenSource stopping, Task run)
        : IAsyncDisposable
    {
        public ProjectionLog Log => log;

        public Task Run => run;

        public RedisProjectionStore<Widget> Store => host.Services.GetRequiredService<RedisProjectionStore<Widget>>();

        public IReadModelRepository<Widget> Repository => host.Services.GetRequiredService<IReadModelRepository<Widget>>();

        public Task CancelAsync() => stopping.CancelAsync();

        public async Task StopAsync()
        {
            await stopping.CancelAsync();
            await run.WaitAsync(Timeout);
        }

        public async ValueTask DisposeAsync()
        {
            await StopAsync();
            await host.StopAsync();
            host.Dispose();
            stopping.Dispose();
        }
    }
}

public sealed record WidgetCreated : Event
{
    public string Name { get; init; } = "";
}

public sealed record WidgetIncremented : Event
{
    public Guid IncrementId { get; init; }
}
