using NCafe.Core.Exceptions;
using System.Text.Json;

namespace NCafe.Infrastructure.MessageBrokers.RabbitMQ;

internal enum MessageFailure { Transient, Permanent }

internal static class MessageFailureClassifier
{
    public static MessageFailure Classify(Exception exception) => exception switch
    {
        DomainException or ArgumentException or JsonException => MessageFailure.Permanent,
        _ => MessageFailure.Transient,
    };
}
