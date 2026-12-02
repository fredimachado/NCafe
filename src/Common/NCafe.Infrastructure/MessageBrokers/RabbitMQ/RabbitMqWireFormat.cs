using System.Reflection;
using System.Text.Json;
using NCafe.Core.MessageBus;

namespace NCafe.Infrastructure.MessageBrokers.RabbitMQ;

internal static class RabbitMqWireFormat
{
    public static string RoutingKey(Type messageType)
        => JsonNamingPolicy.SnakeCaseLower.ConvertName(messageType.Name);

    public static string PublishExchange(string configuredExchange)
        => !string.IsNullOrWhiteSpace(configuredExchange) ? configuredExchange : Assembly.GetEntryAssembly().GetName().Name;

    public static string SubscribeExchange(Type messageType, string configuredExchange)
        => messageType.GetCustomAttribute<MessageAttribute>()?.ExchangeName ?? PublishExchange(configuredExchange);

    // The runtime type matters because serializing through IBusMessage gives "{}".
    public static byte[] Serialize(IBusMessage message)
        => JsonSerializer.SerializeToUtf8Bytes(message, message.GetType());

    public static object Deserialize(ReadOnlySpan<byte> body, Type messageType)
        => JsonSerializer.Deserialize(body, messageType)
           ?? throw new JsonException($"Message body for {messageType.Name} is null.");
}
