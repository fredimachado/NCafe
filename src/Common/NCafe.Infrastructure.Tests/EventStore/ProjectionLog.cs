using Microsoft.Extensions.Logging;
using NCafe.Infrastructure.EventStore;
using NCafe.Infrastructure.Tests.ReadModels;

namespace NCafe.Infrastructure.Tests.EventStore;

// Records every log entry of one projection and completes waiters. Each waiter sees every entry once, in order,
// so a waiter's predicate may count.
internal sealed class ProjectionLog : ILogger<EventStoreProjectionService<Widget>>
{
    private const string OriginalFormat = "{OriginalFormat}";
    private static readonly TimeSpan WaitTimeout = TimeSpan.FromSeconds(30);

    private readonly object _gate = new();
    private readonly List<Entry> _entries = [];
    private readonly List<(Func<Entry, bool> Match, TaskCompletionSource<Entry> Done)> _waiters = [];

    public IReadOnlyList<Entry> Entries
    {
        get
        {
            lock (_gate)
            {
                return [.. _entries];
            }
        }
    }

    public int Count
    {
        get
        {
            lock (_gate)
            {
                return _entries.Count;
            }
        }
    }

    public Task<Entry> WaitFor(Func<Entry, bool> match)
    {
        var done = new TaskCompletionSource<Entry>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_gate)
        {
            var found = _entries.FirstOrDefault(match);
            if (found is not null)
            {
                return Task.FromResult(found);
            }

            _waiters.Add((match, done));
        }

        return done.Task.WaitAsync(WaitTimeout);
    }

    public Task<Entry> Committed(Guid readModelId) =>
        WaitFor(entry => entry.Template.StartsWith("Committed ", StringComparison.Ordinal) && Equals(entry["ReadModelId"], readModelId));

    public Task<Entry> Error(int number) => Nth(number, entry => entry.Level == LogLevel.Error);

    public Task<Entry> ErrorWith<TException>() where TException : Exception =>
        WaitFor(entry => entry.Level == LogLevel.Error && entry.Exception is TException);

    public Task<Entry> Nth(int number, Func<Entry, bool> match)
    {
        var seen = 0;
        return WaitFor(entry => match(entry) && ++seen == number);
    }

    public Task<Entry> SubscribedAfter(Entry entry) =>
        WaitFor(next => next.Index > entry.Index && next.Template.StartsWith("Subscribing ", StringComparison.Ordinal));

    // The Received entries logged at or after the given index.
    public IReadOnlyList<(ulong Position, string EventType)> ReceivedFrom(int index) =>
        [.. Entries.Where(entry => entry.Index >= index && entry.Template.StartsWith("Received ", StringComparison.Ordinal))
                   .Select(entry => ((ulong)entry["Position"]!, (string)entry["EventType"]!))];

    public int ErrorCount => Entries.Count(entry => entry.Level == LogLevel.Error);

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    // Runs on the projection's own thread for every entry, after waiters complete, so a test can hold the projection
    // at a point it logs. Set it only while the projection is held, so it never changes mid-entry.
    public Action<Entry>? OnEntry { get; set; }

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
        Func<TState, Exception?, string> formatter)
    {
        var values = state as IEnumerable<KeyValuePair<string, object?>> ?? [];
        Entry entry;
        lock (_gate)
        {
            entry = new Entry(_entries.Count, logLevel, exception, values.ToDictionary(),
                formatter(state, exception), TimeProvider.System.GetTimestamp());
            _entries.Add(entry);
            foreach (var waiter in _waiters.ToList())
            {
                if (waiter.Match(entry))
                {
                    _waiters.Remove(waiter);
                    waiter.Done.TrySetResult(entry);
                }
            }
        }

        OnEntry?.Invoke(entry);
    }

    internal sealed record Entry(int Index, LogLevel Level, Exception? Exception, Dictionary<string, object?> State,
        string Message, long Timestamp)
    {
        public string Template => State.TryGetValue(OriginalFormat, out var format) ? format as string ?? "" : "";

        public object? this[string key] => State.TryGetValue(key, out var value) ? value : null;

        public ulong Position => (ulong)this["Position"]!;
    }
}
