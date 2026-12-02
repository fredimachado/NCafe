using NCafe.Infrastructure.EventStore;
using Shouldly;

namespace NCafe.Infrastructure.Tests.EventStore;

public sealed class ProjectionResubscribeSettingsTests
{
    [Theory]
    [InlineData(1, 1)]
    [InlineData(2, 2)]
    [InlineData(3, 4)]
    [InlineData(10, 30)]
    public void DelayBefore_DoublesUpToMaxDelay(int failures, int expectedSeconds)
    {
        var settings = new ProjectionResubscribeSettings
        {
            InitialDelay = TimeSpan.FromSeconds(1),
            MaxDelay = TimeSpan.FromSeconds(30),
        };

        settings.DelayBefore(failures).ShouldBe(TimeSpan.FromSeconds(expectedSeconds));
    }
}
