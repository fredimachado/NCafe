using NCafe.Infrastructure.MessageBrokers.RabbitMQ;
using Shouldly;

namespace NCafe.Infrastructure.Tests.MessageBrokers;

public sealed class ConsumerRetrySettingsTests
{
    [Theory]
    [InlineData(2, 200)]
    [InlineData(3, 400)]
    [InlineData(4, 800)]
    public void DelayBefore_DoublesFromInitialDelay(int nextAttempt, int expectedMilliseconds)
    {
        var retry = new ConsumerRetrySettings { InitialDelay = TimeSpan.FromMilliseconds(200) };

        retry.DelayBefore(nextAttempt).ShouldBe(TimeSpan.FromMilliseconds(expectedMilliseconds));
    }
}
