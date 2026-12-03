using FakeItEasy;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NCafe.Core.MessageBus;
using NCafe.Infrastructure.MessageBrokers.RabbitMQ;
using RabbitMQ.Client;
using Shouldly;

namespace NCafe.Infrastructure.Tests.MessageBrokers;

public sealed class RabbitMqConsumerDisposeTests
{
    [Fact]
    public async Task Dispose_LeavesTheSharedConnectionOpen()
    {
        var connection = A.Fake<IConnection>();
        var channel = A.Fake<IChannel>();
        A.CallTo(() => connection.CreateChannelAsync(A<CreateChannelOptions?>._, A<CancellationToken>._))
            .Returns(Task.FromResult(channel));
        var subscriber = new RabbitMqMessageSubscriber();
        subscriber.Subscribe<DisposeTestMessage>((_, _) => Task.CompletedTask);
        var services = new ServiceCollection().BuildServiceProvider();
        var consumer = new RabbitMqConsumerService(
            services,
            connection,
            subscriber,
            Options.Create(new RabbitMqSettings
            {
                ExchangeName = "dispose-test",
                QueuePrefix = "dispose",
                Retry = new ConsumerRetrySettings { MaxAttempts = 1, InitialDelay = TimeSpan.Zero },
            }),
            NullLogger<RabbitMqConsumerService>.Instance);

        await consumer.StartAsync(CancellationToken.None);
        consumer.Dispose();

        A.CallTo(() => channel.Dispose()).MustHaveHappened();
        A.CallTo(() => connection.Dispose()).MustNotHaveHappened();
        A.CallTo(() => connection.DisposeAsync()).MustNotHaveHappened();
        A.CallTo(() => connection.CloseAsync(A<ushort>._, A<string>._, A<TimeSpan>._, A<bool>._, A<CancellationToken>._))
            .MustNotHaveHappened();
    }

    private sealed record DisposeTestMessage(Guid Id) : IBusMessage;
}
