using System.Text.Json;
using NCafe.Contracts;
using PactNet.Infrastructure.Outputters;
using PactNet.Verifier;

namespace NCafe.Cashier.Api.Tests.Contracts;

public sealed class PactMessageVerifierTests
{
    [Fact]
    public async Task MessageVerification_HoldsMutexWhenSelectingPort()
    {
        PactFiles.RequireUsageTrackingDisabled();
        var pact = PactFiles.Committed("Barista", "Cashier");
        using var json = JsonDocument.Parse(File.ReadAllText(pact.FullName));
        var interaction = json.RootElement.GetProperty("interactions")[0];
        var content = interaction.GetProperty("contents").GetProperty("content");
        var metadata = interaction.GetProperty("metadata").Deserialize<Dictionary<string, string>>();
        var description = interaction.GetProperty("description").GetString();

        var portSelected = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var allowBind = new ManualResetEventSlim();
        var output = new OnPortSelected(() =>
        {
            portSelected.TrySetResult();
            allowBind.Wait();
        });
        var verification = Task.Run(() => PactFiles.VerifyExclusively(() =>
        {
            using var verifier = new PactVerifier("Cashier", new PactVerifierConfig { Outputters = [output] });
            verifier.WithHttpEndpoint(new Uri("http://localhost"))
                .WithMessages(scenarios => scenarios.Add(description, builder => builder
                    .WithMetadata(metadata)
                    .WithContent(() => content)))
                .WithFileSource(pact)
                // The pact has two interactions; this test registers only interactions[0].
                .WithFilter(description)
                .Verify();
        }));

        try
        {
            if (await Task.WhenAny(portSelected.Task, verification) == verification)
            {
                await verification;
                Assert.Fail("PactNet did not log its port selection before binding.");
            }

            await Task.Run(() =>
            {
                using var mutex = new Mutex(false, PactFiles.MessageVerifierMutexName);
                var acquired = mutex.WaitOne(0);
                if (acquired)
                {
                    mutex.ReleaseMutex();
                }

                Assert.False(acquired, "PactNet selected its message port without holding the cross-process mutex.");
            });
        }
        finally
        {
            allowBind.Set();
            await verification;
        }
    }

    private sealed class OnPortSelected(Action action) : IOutput
    {
        public void WriteLine(string line)
        {
            if (line.StartsWith("Starting messaging provider at ", StringComparison.Ordinal))
            {
                action();
            }
        }
    }
}
