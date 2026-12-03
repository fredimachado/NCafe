using System.Text.Json;
using NCafe.Contracts;
using PactNet.Infrastructure.Outputters;
using PactNet.Verifier;

namespace NCafe.Cashier.Api.Tests.Contracts;

public sealed class PactMessageVerifierTests
{
    [Fact]
    public async Task ConcurrentMessageVerifications_CanBothStartTheirListeners()
    {
        PactFiles.RequireUsageTrackingDisabled();
        var pact = PactFiles.Committed("Barista", "Cashier");
        using var json = JsonDocument.Parse(File.ReadAllText(pact.FullName));
        var interaction = json.RootElement.GetProperty("interactions")[0];
        var content = interaction.GetProperty("contents").GetProperty("content");
        var metadata = interaction.GetProperty("metadata").Deserialize<Dictionary<string, string>>();
        var description = interaction.GetProperty("description").GetString();

        var portSelected = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var allowFirstBind = new ManualResetEventSlim();
        var first = Task.Run(() => Verify(new OnOutput("Starting messaging provider at ", () =>
        {
            portSelected.TrySetResult();
            allowFirstBind.Wait();
        })));

        try
        {
            if (await Task.WhenAny(portSelected.Task, first) == first)
            {
                await first;
                Assert.Fail("PactNet did not log its port selection before binding.");
            }

            await Task.Run(() =>
            {
                // Without the mutex, let the second verifier bind before the first tries the same port.
                using var mutex = new Mutex(false, @"Global\NCafe.PactMessageVerifier");
                if (!mutex.WaitOne(0))
                {
                    allowFirstBind.Set();
                    Verify();
                    return;
                }

                mutex.ReleaseMutex();
                Verify(new OnOutput("Starting verification", () =>
                {
                    allowFirstBind.Set();
                    first.GetAwaiter().GetResult();
                }));
                Assert.Fail("PactNet selected its message port without holding the cross-process mutex.");
            });
        }
        finally
        {
            allowFirstBind.Set();
            await first;
        }

        void Verify(IOutput? output = null)
        {
            PactFiles.VerifyExclusively(() =>
            {
                using var verifier = new PactVerifier("Cashier", new PactVerifierConfig { Outputters = output is null ? [] : [output] });
                verifier.WithHttpEndpoint(new Uri("http://localhost"))
                    .WithMessages(scenarios => scenarios.Add(description, builder => builder
                        .WithMetadata(metadata)
                        .WithContent(() => content)))
                    .WithFileSource(pact)
                    .Verify();
            });
        }
    }

    private sealed class OnOutput(string prefix, Action action) : IOutput
    {
        public void WriteLine(string line)
        {
            if (line.StartsWith(prefix, StringComparison.Ordinal))
            {
                action();
            }
        }
    }
}
