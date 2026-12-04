using System.Text.Json;
using System.Text.Json.Nodes;
using FakeItEasy;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NCafe.Core.MessageBus;
using NCafe.Infrastructure.MessageBrokers.RabbitMQ;
using PactNet.Infrastructure.Outputters;
using PactNet.Matchers;
using RabbitMQ.Client;
using Shouldly;
using Xunit.Abstractions;

namespace NCafe.Contracts;

internal static class PactFiles
{
    public const string UpdateVariable = "NCAFE_UPDATE_CONTRACTS";
    public const string GuidPattern = "^[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}$";
    internal const string MessageVerifierMutexName = @"Global\NCafe.PactMessageVerifier";

    public static FileInfo Committed(string consumer, string provider)
        => new(Path.Combine(RepositoryFiles.Root().FullName, "contracts", "pacts", $"{consumer}-{provider}.json"));

    public static void RequireUsageTrackingDisabled()
        => Assert.True(Environment.GetEnvironmentVariable("PACT_DO_NOT_TRACK") == "true",
            "Set PACT_DO_NOT_TRACK=true in the test host with contracts/contracts.runsettings before calling PactNet.");

    // PactNet chooses a port before binding in WithMessages and closes the listener on disposal.
    public static void VerifyExclusively(Action verify)
    {
        using var mutex = new Mutex(false, MessageVerifierMutexName);
        var timeout = TimeSpan.FromMinutes(2);
        try
        {
            Assert.True(mutex.WaitOne(timeout), $"Timed out after {timeout} waiting for the Pact message verifier mutex.");
        }
        catch (AbandonedMutexException)
        {
            // WaitOne transferred ownership after the previous holder exited.
        }

        try
        {
            verify();
        }
        finally
        {
            mutex.ReleaseMutex();
        }
    }

    public static void MatchCommitted(FileInfo generated, FileInfo committed)
    {
        var generatedJson = JsonNode.Parse(File.ReadAllText(generated.FullName))!;
        RequireEachInteractionOnce(generatedJson);

        if (Environment.GetEnvironmentVariable(UpdateVariable) == "true")
        {
            committed.Directory!.Create();
            generated.CopyTo(committed.FullName, overwrite: true);
            return;
        }

        var update = $"Run the consumer tests with --environment {UpdateVariable}=true, run the provider tests, and commit the file.";
        if (!committed.Exists)
        {
            Assert.Fail($"No committed contract at {committed.FullName}. {update}");
        }

        var committedJson = JsonNode.Parse(File.ReadAllText(committed.FullName));
        if (!JsonNode.DeepEquals(generatedJson, committedJson))
        {
            Assert.Fail($"The consumer's expectations changed: {committed.FullName} no longer matches. {update}");
        }
    }

    // PactNet 5.0.1 writes the pact after each verified interaction, merging it into the file it wrote before. Its
    // pact_models 1.2.8 joins the file's interactions, sorted by description, with the builder's, in declaration order,
    // as if both were sorted. Declared out of description order, an interaction can be written twice
    // (pact-foundation/pact-reference#550, fixed in pact_models 1.3.15).
    private static void RequireEachInteractionOnce(JsonNode pact)
    {
        var repeated = pact["interactions"]!.AsArray()
            .GroupBy(interaction => (string)interaction!["description"]! + interaction["providerStates"]?.ToJsonString())
            .Where(copies => copies.Count() > 1)
            .Select(copies => $"\"{copies.First()!["description"]}\"")
            .ToList();
        if (repeated.Count > 0)
        {
            Assert.Fail($"The generated pact lists {string.Join(", ", repeated)} more than once. " +
                "Declare the consumer's interactions in description order.");
        }
    }

    // Examples have one element per array and use GUID-shaped strings only for Guid properties.
    public static object BodyExpectation(JsonElement example) => Match.Type(Matchable(example));

    private static object Matchable(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.Object => element.EnumerateObject().ToDictionary(property => property.Name, property => Matchable(property.Value)),
        JsonValueKind.Array => Match.MinType(Matchable(element.EnumerateArray().Single()), 1),
        JsonValueKind.String when Guid.TryParseExact(element.GetString(), "D", out _) => Match.Regex(element.GetString()!, GuidPattern),
        _ => element,
    };
}

// What a provider's real RabbitMqPublisher sends, captured from a fake channel, for verifying against a contract.
internal static class PublishCapture
{
    public sealed record Published(string Exchange, string RoutingKey, string? MessageId, string? CorrelationId, byte[] Body);

    // configuration is the provider's own, so the exchange is the one its appsettings.json names.
    public static async Task<Published> PublishAsync(IConfiguration configuration, IBusMessage message, MessageIdentity identity)
    {
        var settings = configuration.GetSection(RabbitMqSettings.SectionName).Get<RabbitMqSettings>() ?? new RabbitMqSettings();
        var connection = A.Fake<IConnection>();
        var channel = A.Fake<IChannel>();
        A.CallTo(() => connection.CreateChannelAsync(A<CreateChannelOptions?>._, A<CancellationToken>._))
            .Returns(Task.FromResult(channel));
        Published? published = null;
        A.CallTo(() => channel.BasicPublishAsync(A<string>._, A<string>._, A<bool>._, A<BasicProperties>._,
                A<ReadOnlyMemory<byte>>._, A<CancellationToken>._))
            .Invokes((string exchange, string routingKey, bool _, BasicProperties properties, ReadOnlyMemory<byte> body, CancellationToken _) =>
                published = new Published(exchange, routingKey, properties.MessageId, properties.CorrelationId, body.ToArray()));
        var publisher = new RabbitMqPublisher(connection, Options.Create(settings), NullLogger<RabbitMqPublisher>.Instance);

        await publisher.Publish(message, identity, TimeSpan.FromSeconds(30), CancellationToken.None);
        return published.ShouldNotBeNull();
    }
}

// xUnit drops the console report PactNet writes by default.
// PactNet's MessagingProvider can write after the test has ended; WriteLine must not throw then.
internal sealed class XunitPactOutput(ITestOutputHelper output) : IOutput
{
    public void WriteLine(string line)
    {
        try
        {
            output.WriteLine(line);
        }
        catch (InvalidOperationException)
        {
            Console.Error.WriteLine($"[pact, after the test ended] {line}");
        }
    }
}
