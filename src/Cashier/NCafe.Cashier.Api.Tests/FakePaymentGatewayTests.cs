using NCafe.Cashier.Api.Payments;
using NCafe.Cashier.Domain.Payments;
using NCafe.Cashier.Domain.ValueObjects;
using Shouldly;

namespace NCafe.Cashier.Api.Tests;

public class FakePaymentGatewayTests
{
    private const string Key = "0f8fad5bd9cb469fa16570867728950e-1";

    [Fact]
    public async Task DecliningToken_Declines()
    {
        var result = await new FakePaymentGateway().Charge(Request(FakePaymentGateway.DecliningToken), CancellationToken.None);

        result.ShouldBe(new PaymentResult.Declined("Card declined (test card)."));
    }

    [Theory]
    [InlineData("tok_approve")]
    [InlineData("tok_declinE")]
    [InlineData("any-other-token")]
    public async Task AnyOtherToken_ApprovesWithAReferenceFromTheKey(string token)
    {
        var result = await new FakePaymentGateway().Charge(Request(token), CancellationToken.None);

        result.ShouldBe(new PaymentResult.Approved($"fake-{Key}"));
    }

    [Theory]
    [InlineData("tok_approve")]
    [InlineData(FakePaymentGateway.DecliningToken)]
    public async Task SameRequest_SameAnswer(string token)
    {
        // Two instances stand for two cashier-api processes, or one before and after a restart.
        var first = await new FakePaymentGateway().Charge(Request(token), CancellationToken.None);
        var again = await new FakePaymentGateway().Charge(Request(token), CancellationToken.None);

        again.ShouldBe(first);
    }

    private static PaymentRequest Request(string token) => new(Key, 9m, new PaymentToken(token));
}
