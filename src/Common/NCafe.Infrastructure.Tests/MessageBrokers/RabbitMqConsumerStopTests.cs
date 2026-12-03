using System.Collections.Concurrent;
using System.Text.Json;
using FakeItEasy;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NCafe.Core.MessageBus;
using NCafe.Infrastructure.MessageBrokers.RabbitMQ;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using RabbitMQ.Client.Exceptions;
using Shouldly;

namespace NCafe.Infrastructure.Tests.MessageBrokers;

public sealed class RabbitMqConsumerStopTests : IDisposable
{
    // Fails a hung test; no test waits on it for timing.
    private static readonly TimeSpan Hung = TimeSpan.FromSeconds(30);

    private readonly IChannel _channel = A.Fake<IChannel>();
    private readonly TaskCompletionSource _handlerStarted = Signal();
    private readonly TaskCompletionSource _releaseHandler = Signal();
    private IAsyncBasicConsumer? _subscribed;

    [Fact]
    public async Task DeliveryAfterStop_IsNeitherHandledNorSettled()
    {
        var handled = 0;
        var consumer = await StartConsumer((_, _) =>
        {
            handled++;
            return Task.CompletedTask;
        }, new StopLog());

        await consumer.StopAsync(CancellationToken.None);
        await Deliver();

        handled.ShouldBe(0);
        ShouldNotBeSettled();
        A.CallTo(() => _channel.BasicCancelAsync("tag", false, A<CancellationToken>._)).MustHaveHappenedOnceExactly();
    }

    [Fact]
    public async Task StopAfterBackoffElapsed_StartsNoFurtherAttempt()
    {
        var attempts = 0;
        RabbitMqConsumerService? consumer = null;
        Task? stop = null;
        var log = new StopLog(text =>
        {
            // CancelAsync marks the stop before it returns, so the attempt that logged this sees it.
            if (text.StartsWith("Starting attempt 2 ", StringComparison.Ordinal))
            {
                stop = consumer!.StopAsync(CancellationToken.None);
            }
        });
        consumer = await StartConsumer((_, _) =>
        {
            attempts++;
            throw new TimeoutException();
        }, log, maxAttempts: 3);

        await Deliver();

        attempts.ShouldBe(1);
        ShouldNotBeSettled();
        await stop.ShouldNotBeNull().WaitAsync(Hung);
    }

    [Fact]
    public async Task StopWithCancelledToken_LogsWarningAbortsAndDisposes()
    {
        var log = new StopLog();
        var consumer = await StartConsumer(Held, log);
        _ = Deliver();
        await _handlerStarted.Task.WaitAsync(Hung);

        await consumer.StopAsync(new CancellationToken(true));

        log.Warnings.ShouldHaveSingleItem().Message.ShouldContain("1 message(s) in flight");
        ShouldBeAbortedOnce();
        A.CallTo(() => _channel.Dispose()).MustHaveHappenedOnceExactly();
        consumer.Dispose();
        A.CallTo(() => _channel.Dispose()).MustHaveHappenedOnceExactly();
    }

    [Fact]
    public async Task TokenCancelledWhileHandlerHeld_LogsWarningAndReturns()
    {
        var draining = Signal();
        var log = new StopLog(text =>
        {
            if (text.StartsWith("Stopping: waiting for 1 ", StringComparison.Ordinal))
            {
                draining.TrySetResult();
            }
        });
        var consumer = await StartConsumer(Held, log);
        _ = Deliver();
        await _handlerStarted.Task.WaitAsync(Hung);
        using var deadline = new CancellationTokenSource();

        var stop = consumer.StopAsync(deadline.Token);
        await draining.Task.WaitAsync(Hung);
        await deadline.CancelAsync();
        await stop.WaitAsync(Hung);

        log.Warnings.ShouldHaveSingleItem().Message.ShouldContain("1 message(s) in flight");
        ShouldNotBeSettled();
        ShouldBeAbortedOnce();
        A.CallTo(() => _channel.Dispose()).MustHaveHappenedOnceExactly();
    }

    [Fact]
    public async Task BrokerCancelIgnoringToken_DeadlineStillReturns()
    {
        var cancelSent = Signal();
        A.CallTo(() => _channel.BasicCancelAsync(A<string>._, A<bool>._, A<CancellationToken>._)).ReturnsLazily(() =>
        {
            cancelSent.TrySetResult();
            return new TaskCompletionSource().Task;
        });
        var log = new StopLog();
        var consumer = await StartConsumer(Handled, log);
        using var deadline = new CancellationTokenSource();

        var stop = consumer.StopAsync(deadline.Token);
        await cancelSent.Task.WaitAsync(Hung);
        await deadline.CancelAsync();
        await stop.WaitAsync(Hung);

        log.Warnings.ShouldHaveSingleItem().Message.ShouldContain("0 message(s) in flight");
        ShouldBeAbortedOnce();
        A.CallTo(() => _channel.Dispose()).MustHaveHappenedOnceExactly();
    }

    [Fact]
    public async Task CloseIgnoringToken_DeadlineStillAbortsAndDisposes()
    {
        var closeSent = Signal();
        A.CallTo(() => _channel.CloseAsync(A<ushort>._, A<string>._, false, A<CancellationToken>._)).ReturnsLazily(() =>
        {
            closeSent.TrySetResult();
            return new TaskCompletionSource().Task;
        });
        var log = new StopLog();
        var consumer = await StartConsumer(Handled, log);
        using var deadline = new CancellationTokenSource();

        var stop = consumer.StopAsync(deadline.Token);
        await closeSent.Task.WaitAsync(Hung);
        await deadline.CancelAsync();
        await stop.WaitAsync(Hung);

        log.Warnings.ShouldHaveSingleItem().Message.ShouldContain("0 message(s) in flight");
        ShouldBeAbortedOnce();
        A.CallTo(() => _channel.Dispose()).MustHaveHappenedOnceExactly();
    }

    [Fact]
    public async Task CloseThrowsAlreadyClosed_StopReturnsAndDisposes()
    {
        A.CallTo(() => _channel.CloseAsync(A<ushort>._, A<string>._, false, A<CancellationToken>._))
            .ThrowsAsync(new AlreadyClosedException(new ShutdownEventArgs(ShutdownInitiator.Peer, 320, "closed by the broker")));
        var log = new StopLog();
        var consumer = await StartConsumer(Handled, log);

        await consumer.StopAsync(CancellationToken.None);

        log.Warnings.ShouldBeEmpty();
        A.CallTo(() => _channel.CloseAsync(A<ushort>._, A<string>._, true, A<CancellationToken>._)).MustNotHaveHappened();
        A.CallTo(() => _channel.Dispose()).MustHaveHappenedOnceExactly();
        consumer.Dispose();
        A.CallTo(() => _channel.Dispose()).MustHaveHappenedOnceExactly();
    }

    [Fact]
    public async Task CloseFailsBeforeTheDeadline_LogsWarningAbortsAndDisposes()
    {
        A.CallTo(() => _channel.CloseAsync(A<ushort>._, A<string>._, false, A<CancellationToken>._))
            .ThrowsAsync(new TimeoutException());
        var log = new StopLog();
        var consumer = await StartConsumer(Handled, log);

        await consumer.StopAsync(CancellationToken.None);

        var warning = log.Warnings.ShouldHaveSingleItem();
        warning.Exception.ShouldBeOfType<TimeoutException>();
        warning.Message.ShouldContain("tag");
        ShouldBeAbortedOnce();
        A.CallTo(() => _channel.Dispose()).MustHaveHappenedOnceExactly();
        consumer.Dispose();
        A.CallTo(() => _channel.Dispose()).MustHaveHappenedOnceExactly();
    }

    [Fact]
    public async Task StopTwice_ReturnsNormally()
    {
        var consumer = await StartConsumer(Handled, new StopLog());

        await consumer.StopAsync(CancellationToken.None);
        await consumer.StopAsync(CancellationToken.None);

        A.CallTo(() => _channel.BasicCancelAsync(A<string>._, A<bool>._, A<CancellationToken>._)).MustHaveHappenedOnceExactly();
        A.CallTo(() => _channel.CloseAsync(A<ushort>._, A<string>._, false, A<CancellationToken>._)).MustHaveHappenedOnceExactly();
        A.CallTo(() => _channel.Dispose()).MustHaveHappenedOnceExactly();
    }

    [Fact]
    public async Task RepeatStopAfterTheDeadline_SharesTheFirstStop()
    {
        var log = new StopLog();
        var consumer = await StartConsumer(Held, log);
        _ = Deliver();
        await _handlerStarted.Task.WaitAsync(Hung);
        await consumer.StopAsync(new CancellationToken(true));
        log.Warnings.ShouldHaveSingleItem();

        var repeat = consumer.StopAsync(CancellationToken.None);

        repeat.IsCompletedSuccessfully.ShouldBeTrue();
        _releaseHandler.Task.IsCompleted.ShouldBeFalse();
        log.Warnings.ShouldHaveSingleItem();
    }

    [Fact]
    public async Task AbortThatNeverCompletes_StopReturnsAndTheChannelIsDisposedWhenTheAbortCompletes()
    {
        var abort = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var disposed = Signal();
        A.CallTo(() => _channel.CloseAsync(A<ushort>._, A<string>._, true, A<CancellationToken>._)).Returns(abort.Task);
        A.CallTo(() => _channel.Dispose()).Invokes(() => disposed.TrySetResult());
        var log = new StopLog();
        var consumer = await StartConsumer(Held, log);
        _ = Deliver();
        await _handlerStarted.Task.WaitAsync(Hung);

        await consumer.StopAsync(new CancellationToken(true)).WaitAsync(Hung);

        log.Warnings.ShouldHaveSingleItem().Message.ShouldContain("1 message(s) in flight");
        ShouldBeAbortedOnce();
        A.CallTo(() => _channel.Dispose()).MustNotHaveHappened();
        consumer.Dispose();
        A.CallTo(() => _channel.Dispose()).MustNotHaveHappened();

        abort.SetResult();
        await disposed.Task.WaitAsync(Hung);
        A.CallTo(() => _channel.Dispose()).MustHaveHappenedOnceExactly();
    }

    [Fact]
    public async Task ChannelDisposeThrows_StopLogsWarningAndStillStopsTheOtherChannel()
    {
        IChannel[] channels = [A.Fake<IChannel>(), A.Fake<IChannel>()];
        FirstDisposeThrows(channels);
        var log = new StopLog();
        var consumer = await StartTwoConsumers(channels, log);

        await consumer.StopAsync(CancellationToken.None);

        ShouldBeTheDisposeWarning(log.Warnings.ShouldHaveSingleItem());
        foreach (var channel in channels)
        {
            A.CallTo(() => channel.CloseAsync(A<ushort>._, A<string>._, false, A<CancellationToken>._)).MustHaveHappenedOnceExactly();
            A.CallTo(() => channel.CloseAsync(A<ushort>._, A<string>._, true, A<CancellationToken>._)).MustNotHaveHappened();
            A.CallTo(() => channel.Dispose()).MustHaveHappenedOnceExactly();
        }

        consumer.Dispose();
        foreach (var channel in channels)
        {
            A.CallTo(() => channel.Dispose()).MustHaveHappenedOnceExactly();
        }
    }

    [Fact]
    public async Task ChannelDisposeThrowsAfterTheDeadlineAbort_IsLoggedAsAWarning()
    {
        FirstDisposeThrows(_channel);
        var log = new StopLog();
        var consumer = await StartConsumer(Held, log);
        _ = Deliver();
        await _handlerStarted.Task.WaitAsync(Hung);

        // The fake abort completes at once, so the abandoned abort task disposes before StopAsync returns.
        await consumer.StopAsync(new CancellationToken(true));

        log.Warnings.Length.ShouldBe(2);
        log.Warnings[0].Message.ShouldContain("1 message(s) in flight");
        ShouldBeTheDisposeWarning(log.Warnings[1]);
        ShouldBeAbortedOnce();
        A.CallTo(() => _channel.Dispose()).MustHaveHappenedOnceExactly();
    }

    [Fact]
    public async Task ChannelDisposeThrowsWithoutAStop_DisposeStillDisposesTheOtherChannel()
    {
        IChannel[] channels = [A.Fake<IChannel>(), A.Fake<IChannel>()];
        FirstDisposeThrows(channels);
        var log = new StopLog();
        var consumer = await StartTwoConsumers(channels, log);

        consumer.Dispose();

        ShouldBeTheDisposeWarning(log.Warnings.ShouldHaveSingleItem());
        foreach (var channel in channels)
        {
            A.CallTo(() => channel.Dispose()).MustHaveHappenedOnceExactly();
        }
    }

    public void Dispose() => _releaseHandler.TrySetResult();

    private Task<RabbitMqConsumerService> StartConsumer(
        Func<IServiceProvider, StopTestMessage, Task> handler, StopLog log, int maxAttempts = 1)
    {
        var subscriber = new RabbitMqMessageSubscriber();
        subscriber.Subscribe(handler);
        return StartConsumer(subscriber, log, maxAttempts, (_channel, "tag"));
    }

    // One subscription per channel, in the order the consumer creates them.
    private async Task<RabbitMqConsumerService> StartConsumer(
        RabbitMqMessageSubscriber subscriber, StopLog log, int maxAttempts, params (IChannel Channel, string Tag)[] channels)
    {
        var connection = A.Fake<IConnection>();
        A.CallTo(() => connection.CreateChannelAsync(A<CreateChannelOptions?>._, A<CancellationToken>._))
            .ReturnsNextFromSequence([.. channels.Select(c => Task.FromResult(c.Channel))]);
        foreach (var (channel, tag) in channels)
        {
            A.CallTo(() => channel.BasicConsumeAsync(A<string>._, A<bool>._, A<string>._, A<bool>._, A<bool>._,
                    A<IDictionary<string, object?>?>._, A<IAsyncBasicConsumer>._, A<CancellationToken>._))
                .ReturnsLazily(call =>
                {
                    _subscribed = call.GetArgument<IAsyncBasicConsumer>(6)!;
                    return Task.FromResult(tag);
                });
        }

        var consumer = new RabbitMqConsumerService(
            new ServiceCollection().BuildServiceProvider(),
            connection,
            subscriber,
            Options.Create(new RabbitMqSettings
            {
                ExchangeName = "stop-test",
                QueuePrefix = "stop",
                Retry = new ConsumerRetrySettings { MaxAttempts = maxAttempts, InitialDelay = TimeSpan.Zero },
            }),
            log);
        await consumer.StartAsync(CancellationToken.None);
        return consumer;
    }

    // Completes when the consumer's callback returns, as the client's dispatcher would see it.
    private Task Deliver() => _subscribed.ShouldNotBeNull().HandleBasicDeliverAsync("tag", 1, false, "x", "rk",
        new BasicProperties { MessageId = "m" }, JsonSerializer.SerializeToUtf8Bytes(new StopTestMessage(Guid.NewGuid())),
        CancellationToken.None);

    private Task<RabbitMqConsumerService> StartTwoConsumers(IChannel[] channels, StopLog log)
    {
        var subscriber = new RabbitMqMessageSubscriber();
        subscriber.Subscribe<StopTestMessage>(Handled);
        subscriber.Subscribe<OtherStopTestMessage>((_, _) => Task.CompletedTask);
        return StartConsumer(subscriber, log, maxAttempts: 1, (channels[0], "tag-1"), (channels[1], "tag-2"));
    }

    // The client's Dispose rethrows a server-initiated close that failed. Which channel is disposed first is not fixed, so
    // whichever is disposed first throws.
    private static void FirstDisposeThrows(params IChannel[] channels)
    {
        var disposals = 0;
        foreach (var channel in channels)
        {
            A.CallTo(() => channel.Dispose()).Invokes(() =>
            {
                if (Interlocked.Increment(ref disposals) == 1)
                {
                    throw new InvalidOperationException("server-initiated close failed");
                }
            });
        }
    }

    private static void ShouldBeTheDisposeWarning((LogLevel Level, string Message, Exception? Exception) warning)
    {
        warning.Exception.ShouldBeOfType<InvalidOperationException>();
        warning.Message.ShouldStartWith("Disposing the channel of consumer tag");
    }

    private static Task Handled(IServiceProvider services, StopTestMessage message) => Task.CompletedTask;

    private async Task Held(IServiceProvider services, StopTestMessage message)
    {
        _handlerStarted.TrySetResult();
        await _releaseHandler.Task;
    }

    private void ShouldNotBeSettled()
    {
        A.CallTo(() => _channel.BasicAckAsync(A<ulong>._, A<bool>._, A<CancellationToken>._)).MustNotHaveHappened();
        A.CallTo(() => _channel.BasicNackAsync(A<ulong>._, A<bool>._, A<bool>._, A<CancellationToken>._)).MustNotHaveHappened();
    }

    private void ShouldBeAbortedOnce()
        => A.CallTo(() => _channel.CloseAsync(A<ushort>._, A<string>._, true, A<CancellationToken>._)).MustHaveHappenedOnceExactly();

    private static TaskCompletionSource Signal() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private sealed class StopLog(Action<string>? onMessage = null) : ILogger<RabbitMqConsumerService>
    {
        private readonly ConcurrentQueue<(LogLevel Level, string Message, Exception? Exception)> _entries = new();

        public (LogLevel Level, string Message, Exception? Exception)[] Warnings
            => [.. _entries.Where(entry => entry.Level == LogLevel.Warning)];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            var message = formatter(state, exception);
            _entries.Enqueue((logLevel, message, exception));
            onMessage?.Invoke(message);
        }
    }

    private sealed record StopTestMessage(Guid Id) : IBusMessage;

    private sealed record OtherStopTestMessage(Guid Id) : IBusMessage;
}
