namespace NCafe.Infrastructure.ReadModels;

// Closed: a commit either happened or met another checkpoint.
internal abstract record CommitResult
{
    private CommitResult() { }

    internal sealed record Committed : CommitResult;

    // StoredCheckpoint is null when no checkpoint is stored.
    internal sealed record Conflict(ulong? StoredCheckpoint) : CommitResult;
}
