using System.Text.Json;
using System.Text.Json.Nodes;
using PactNet.Infrastructure.Outputters;
using PactNet.Matchers;
using Xunit.Abstractions;

namespace NCafe.Contracts;

internal static class PactFiles
{
    public const string UpdateVariable = "NCAFE_UPDATE_CONTRACTS";
    public const string GuidPattern = "^[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}$";

    public static FileInfo Committed(string consumer, string provider)
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "NCafe.slnx")))
            {
                return new FileInfo(Path.Combine(directory.FullName, "contracts", "pacts", $"{consumer}-{provider}.json"));
            }
        }

        throw new DirectoryNotFoundException($"Could not find NCafe.slnx above {AppContext.BaseDirectory}.");
    }

    public static void RequireUsageTrackingDisabled()
        => Assert.True(Environment.GetEnvironmentVariable("PACT_DO_NOT_TRACK") == "true",
            "Set PACT_DO_NOT_TRACK=true in the test host with contracts/contracts.runsettings before calling PactNet.");

    public static void MatchCommitted(FileInfo generated, FileInfo committed)
    {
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

        var generatedJson = JsonNode.Parse(File.ReadAllText(generated.FullName));
        var committedJson = JsonNode.Parse(File.ReadAllText(committed.FullName));
        if (!JsonNode.DeepEquals(generatedJson, committedJson))
        {
            Assert.Fail($"The consumer's expectations changed: {committed.FullName} no longer matches. {update}");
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
