using NCafe.Infrastructure.EventStore;
using Shouldly;

namespace NCafe.Infrastructure.Tests.EventStore;

public sealed class OutboxRelaySettingsTests
{
    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 2)]
    [InlineData(4, 16)]
    [InlineData(5, 30)]
    [InlineData(100, 30)]
    public void RetryDelay_DoublesAndCaps(int retryCount, int expectedSeconds)
    {
        var settings = new OutboxRelaySettings();

        settings.RetryDelay(retryCount).ShouldBe(TimeSpan.FromSeconds(expectedSeconds));
    }

    [Fact]
    public void TimingBudget_FitsMessageTimeout()
    {
        (OutboxRelaySettings.PublishTimeout + OutboxRelaySettings.MaxRetryDelayLimit + OutboxRelaySettings.SettlementMargin)
            .ShouldBeLessThanOrEqualTo(OutboxRelaySettings.MessageTimeout);
        OutboxRelaySettings.SettlementMargin.ShouldBeGreaterThanOrEqualTo(TimeSpan.FromSeconds(10));
    }
}
