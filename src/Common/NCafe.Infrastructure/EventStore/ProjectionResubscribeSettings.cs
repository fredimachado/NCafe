namespace NCafe.Infrastructure.EventStore;

internal sealed class ProjectionResubscribeSettings
{
    public const string SectionName = "EventStore:Resubscribe";

    public TimeSpan InitialDelay { get; set; } = TimeSpan.FromSeconds(1);

    public TimeSpan MaxDelay { get; set; } = TimeSpan.FromSeconds(30);

    // failures >= 1: InitialDelay, doubled per further failure, capped at MaxDelay.
    public TimeSpan DelayBefore(int failures)
    {
        var ticks = InitialDelay.Ticks * Math.Pow(2, failures - 1);
        return ticks >= MaxDelay.Ticks ? MaxDelay : TimeSpan.FromTicks((long)ticks);
    }
}
