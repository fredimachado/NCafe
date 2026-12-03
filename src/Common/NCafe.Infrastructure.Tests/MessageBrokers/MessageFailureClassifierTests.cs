using System.Text.Json;
using NCafe.Core.Exceptions;
using NCafe.Infrastructure.MessageBrokers.RabbitMQ;
using Shouldly;

namespace NCafe.Infrastructure.Tests.MessageBrokers;

public sealed class MessageFailureClassifierTests
{
    [Fact]
    public void DomainException_IsPermanent()
        => MessageFailureClassifier.Classify(new TestDomainException()).ShouldBe(MessageFailure.Permanent);

    [Fact]
    public void ArgumentException_IsPermanent()
        => MessageFailureClassifier.Classify(new ArgumentNullException()).ShouldBe(MessageFailure.Permanent);

    [Fact]
    public void JsonException_IsPermanent()
        => MessageFailureClassifier.Classify(new JsonException()).ShouldBe(MessageFailure.Permanent);

    [Fact]
    public void TimeoutException_IsTransient()
        => MessageFailureClassifier.Classify(new TimeoutException()).ShouldBe(MessageFailure.Transient);

    [Fact]
    public void InvalidOperationException_IsTransient()
        => MessageFailureClassifier.Classify(new InvalidOperationException()).ShouldBe(MessageFailure.Transient);

    [Fact]
    public void AggregateConflictException_IsTransient()
        => MessageFailureClassifier.Classify(new AggregateConflictException(typeof(object), Guid.NewGuid()))
            .ShouldBe(MessageFailure.Transient);
}

internal sealed class TestDomainException() : ConflictException("Test domain failure.");
