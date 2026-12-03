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
        // A key no other test charges, so state kept anywhere would show. The second instance stands for another
        // cashier-api process, or this one after a restart.
        var request = Request(token, $"{Guid.NewGuid():N}-1");
        var gateway = new FakePaymentGateway();

        var first = await gateway.Charge(request, CancellationToken.None);
        var again = await gateway.Charge(request, CancellationToken.None);
        var elsewhere = await new FakePaymentGateway().Charge(request, CancellationToken.None);

        again.ShouldBe(first);
        elsewhere.ShouldBe(first);
    }

    private static PaymentRequest Request(string token, string key = Key) => new(key, 9m, new PaymentToken(token));
}
