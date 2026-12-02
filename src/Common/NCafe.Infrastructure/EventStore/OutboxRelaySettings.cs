namespace NCafe.Infrastructure.EventStore;

internal sealed class OutboxRelaySettings
{
    public const string SectionName = "EventStore:OutboxRelay";

    // Timing budget per delivery: one publish attempt (bounded by PublishTimeout, channel cleanup included),
    // then at most MaxRetryDelayLimit of backoff, then the nack. MessageTimeout must exceed the sum with a
    // SettlementMargin for the nack and acks; otherwise KurrentDB would time out an event the relay is still
    // holding and deliver it again. 10 s + 30 s + 20 s = 60 s.
    public static readonly TimeSpan PublishTimeout = TimeSpan.FromSeconds(10);
    public static readonly TimeSpan MaxRetryDelayLimit = TimeSpan.FromSeconds(30);
    public static readonly TimeSpan SettlementMargin = TimeSpan.FromSeconds(20);
    // Applied only when the relay creates the group (KurrentDB keeps it with the group).
    public static readonly TimeSpan MessageTimeout = TimeSpan.FromSeconds(60);

    public string Stream { get; set; }
    public string GroupName { get; set; }
    public TimeSpan InitialRetryDelay { get; set; } = TimeSpan.FromSeconds(1);
    public TimeSpan MaxRetryDelay { get; set; } = TimeSpan.FromSeconds(30);

    // Used for the group's maxRetryCount only when the relay creates the group. The relay recognises the last
    // delivery from the group's stored maxRetryCount (read at each subscribe), never from this value.
    public int MaxRetryCount { get; set; } = 60;

    // retryCount is the server's count of earlier deliveries of this event (0 on the first).
    public TimeSpan RetryDelay(int retryCount)
    {
        // In double, so a large retryCount cannot overflow TimeSpan before the cap applies.
        var ticks = InitialRetryDelay.Ticks * Math.Pow(2, Math.Max(retryCount, 0));
        return ticks >= MaxRetryDelay.Ticks ? MaxRetryDelay : TimeSpan.FromTicks((long)ticks);
    }
}
