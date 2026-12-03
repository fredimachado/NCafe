using FakeItEasy;
using MediatR;
using NCafe.Cashier.Api.Messaging;
using NCafe.Cashier.Domain.Commands;
using NCafe.Cashier.Domain.Messages;
using NCafe.Contracts;
using PactNet;
using Xunit.Abstractions;

namespace NCafe.Cashier.Api.Tests.Contracts;

public sealed class AdminContractTests(ITestOutputHelper output)
{
    // One test writes every interaction for the pair. The provider uses the same descriptions.
    internal const string ProductCreated = "a product created message";
    internal const string ProductChanged = "a product changed message";
    internal const string ProductDeleted = "a product deleted message";

    private static readonly Guid ProductId = Guid.Parse("3f2504e0-4f89-11d3-9a0c-0305e82c3301");

    [Fact]
    public async Task ExpectedMessages_AreHandled_AndMatchTheCommittedContract()
    {
        PactFiles.RequireUsageTrackingDisabled();
        var directory = new DirectoryInfo(Path.Combine(Path.GetTempPath(), "ncafe-pacts", Guid.NewGuid().ToString("N")));
        try
        {
            var config = new PactConfig { PactDir = directory.FullName, Outputters = [new XunitPactOutput(output)] };
            var pact = Pact.V4("Cashier", "Admin", config).WithMessageInteractions();
            var mediator = A.Fake<IMediator>();
            var subscriber = new ProductMessagesSubscriber(mediator);

            // Declared in description order. Declared as created, changed, deleted, PactNet 5.0.1 wrote "a product changed
            // message" into the pact twice.
            await MessageExpectations.Expect<ProductChangedMessage>(pact, ProductChanged, new ProductChangedMessage(ProductId, "Latte", "Double shot", 4m, 1), subscriber.Handle);
            await MessageExpectations.Expect<ProductCreatedMessage>(pact, ProductCreated, new ProductCreatedMessage(ProductId, "Latte", "Espresso and steamed milk", 3.5m, 0), subscriber.Handle);
            await MessageExpectations.Expect<ProductDeletedMessage>(pact, ProductDeleted, new ProductDeletedMessage(ProductId, 2), subscriber.Handle);

            A.CallTo(() => mediator.Send(new RecordProductInCatalog(ProductId, "Latte", "Espresso and steamed milk", 3.5m, 0), A<CancellationToken>._))
                .MustHaveHappenedOnceExactly();
            A.CallTo(() => mediator.Send(new RecordProductInCatalog(ProductId, "Latte", "Double shot", 4m, 1), A<CancellationToken>._))
                .MustHaveHappenedOnceExactly();
            A.CallTo(() => mediator.Send(new RemoveProductFromCatalog(ProductId, 2), A<CancellationToken>._))
                .MustHaveHappenedOnceExactly();

            var committed = PactFiles.Committed("Cashier", "Admin");
            PactFiles.MatchCommitted(new FileInfo(Path.Combine(directory.FullName, committed.Name)), committed);
        }
        finally
        {
            if (directory.Exists)
            {
                directory.Delete(recursive: true);
            }
        }
    }
}
