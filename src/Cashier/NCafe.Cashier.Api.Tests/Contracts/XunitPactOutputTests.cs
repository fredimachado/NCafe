using System.Text;
using FakeItEasy;
using NCafe.Contracts;
using Shouldly;
using Xunit.Abstractions;

namespace NCafe.Cashier.Api.Tests.Contracts;

[CollectionDefinition(nameof(XunitPactOutputTests), DisableParallelization = true)]
public sealed class XunitPactOutputTestsCollection;

[Collection(nameof(XunitPactOutputTests))]
public sealed class XunitPactOutputTests
{
    [Fact]
    public void WriteLine_WhenHelperHasNoActiveTest_WritesPrefixedLineToStandardError()
    {
        var helper = A.Fake<ITestOutputHelper>();
        A.CallTo(() => helper.WriteLine(A<string>._))
            .Throws(new InvalidOperationException("There is no currently active test."));

        var previous = Console.Error;
        var captured = new StringWriter();
        Console.SetError(captured);
        try
        {
            Should.NotThrow(() => new XunitPactOutput(helper).WriteLine("late line"));
            captured.ToString().ShouldContain("[pact, after the test ended] late line");
        }
        finally
        {
            Console.SetError(previous);
        }
    }

    [Fact]
    public void WriteLine_WhenHelperAccepts_WritesToHelper()
    {
        var helper = A.Fake<ITestOutputHelper>();
        var written = new StringBuilder();
        A.CallTo(() => helper.WriteLine(A<string>._)).Invokes((string line) => written.Append(line));

        new XunitPactOutput(helper).WriteLine("active line");

        written.ToString().ShouldBe("active line");
        A.CallTo(() => helper.WriteLine("active line")).MustHaveHappenedOnceExactly();
    }
}
