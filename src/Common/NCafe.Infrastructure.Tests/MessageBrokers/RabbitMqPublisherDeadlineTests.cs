using FakeItEasy;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NCafe.Core.MessageBus;
using NCafe.Infrastructure.MessageBrokers.RabbitMQ;
using RabbitMQ.Client;
using Shouldly;

namespace NCafe.Infrastructure.Tests.MessageBrokers;

// The fast path of the deadline contract: the attempt itself observes the deadline and ends at once.
public sealed class RabbitMqPublisherDeadlineTests
{
    private static readonly TimeSpan Guard = TimeSpan.FromSeconds(5);
    private readonly RabbitMqPublisher _publisher;

    public RabbitMqPublisherDeadlineTests()
    {
        var connection = A.Fake<IConnection>();
        A.CallTo(() => connection.CreateChannelAsync(A<CreateChannelOptions?>._, A<CancellationToken>._))
            .ReturnsLazily(async (CreateChannelOptions? _, CancellationToken cancellationToken) =>
            {
                await Task.Delay(System.Threading.Timeout.Infinite, cancellationToken);
                return A.Fake<IChannel>();
            });
        _publisher = new RabbitMqPublisher(connection, Options.Create(new RabbitMqSettings { ExchangeName = "test" }),
            NullLogger<RabbitMqPublisher>.Instance);
    }

    [Fact]
    public async Task Publish_AttemptObservesDeadline_ThrowsTimeoutException()
    {
        var error = await Should.ThrowAsync<TimeoutException>(
                () => _publisher.Publish(new TestMessage(), NewIdentity(), TimeSpan.FromMilliseconds(100), CancellationToken.None))
            .WaitAsync(Guard);

        error.GetType().ShouldBe(typeof(TimeoutException));
    }

    [Fact]
    public async Task Publish_CallerCancels_ThrowsOperationCanceled()
    {
        using var caller = new CancellationTokenSource();
        caller.CancelAfter(TimeSpan.FromMilliseconds(100));

        await Should.ThrowAsync<OperationCanceledException>(
                () => _publisher.Publish(new TestMessage(), NewIdentity(), TimeSpan.FromSeconds(30), caller.Token))
            .WaitAsync(Guard);
    }

    private static MessageIdentity NewIdentity() => new(Guid.NewGuid(), Guid.NewGuid());

    private sealed record TestMessage : IBusMessage;
}
