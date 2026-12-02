namespace NCafe.Infrastructure.MessageBrokers.RabbitMQ;

internal class RabbitMqSettings
{
    public const string SectionName = "RabbitMq";

    public string ExchangeName { get; set; }

    public string QueuePrefix { get; set; }

    public ConsumerRetrySettings Retry { get; set; } = new();
}

internal class ConsumerRetrySettings
{
    public int MaxAttempts { get; set; } = 4;

    public TimeSpan InitialDelay { get; set; } = TimeSpan.FromMilliseconds(200);

    public TimeSpan DelayBefore(int nextAttempt) => InitialDelay * Math.Pow(2, nextAttempt - 2);
}
