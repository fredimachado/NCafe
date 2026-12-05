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

    [Fact]
    public async Task RefundFailingToken_ApprovesTheChargeWithARefundFailReference()
    {
        var result = await new FakePaymentGateway().Charge(Request(FakePaymentGateway.RefundFailingToken), CancellationToken.None);

        result.ShouldBe(new PaymentResult.Approved($"fake-refund-fail-{Key}"));
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(2, true)]
    [InlineData(3, true)]
    public async Task Refund_OfARefundFailingCharge_FailsOnlyTheFirstAttempt(int attempt, bool refunded)
    {
        var request = Refund($"fake-refund-fail-{Key}", attempt);

        var result = await new FakePaymentGateway().Refund(request, CancellationToken.None);

        result.ShouldBe(refunded
            ? new RefundResult.Refunded($"fake-{request.IdempotencyKey}")
            : new RefundResult.Failed("Refund failed (test card)."));
    }

    [Fact]
    public async Task Refund_OfAnyOtherCharge_Refunds()
    {
        var request = Refund($"fake-{Key}", 1);

        var result = await new FakePaymentGateway().Refund(request, CancellationToken.None);

        result.ShouldBe(new RefundResult.Refunded($"fake-{request.IdempotencyKey}"));
    }

    [Theory]
    [InlineData("fake-refund-fail-")]
    [InlineData("fake-")]
    public async Task SameRefundRequest_SameAnswerOnAnyInstance(string referencePrefix)
    {
        // A key no other test refunds, so state kept anywhere would show. The second instance stands for another
        // cashier-api process, or this one after a restart.
        var orderKey = $"{Guid.NewGuid():N}";
        var request = new RefundRequest($"{orderKey}-refund-1", 1, $"{referencePrefix}{orderKey}-1", 9m);
        var gateway = new FakePaymentGateway();

        var first = await gateway.Refund(request, CancellationToken.None);
        var again = await gateway.Refund(request, CancellationToken.None);
        var elsewhere = await new FakePaymentGateway().Refund(request, CancellationToken.None);

        again.ShouldBe(first);
        elsewhere.ShouldBe(first);
    }

    [Fact]
    public async Task UnreachableToken_ThrowsTheFirstTimeAndApprovesWhenSentAgain()
    {
        var request = Request(FakePaymentGateway.UnreachableToken, $"{Guid.NewGuid():N}-1");
        var gateway = new FakePaymentGateway();

        var exception = await Should.ThrowAsync<HttpRequestException>(() => gateway.Charge(request, CancellationToken.None));
        var again = await gateway.Charge(request, CancellationToken.None);

        exception.Message.ShouldBe("Payment gateway unreachable (test card).");
        again.ShouldBe(new PaymentResult.Approved($"fake-{request.IdempotencyKey}"));
    }

    [Fact]
    public async Task UnreachableToken_FailsOncePerKey()
    {
        var gateway = new FakePaymentGateway();
        var first = Request(FakePaymentGateway.UnreachableToken, $"{Guid.NewGuid():N}-1");
        var second = Request(FakePaymentGateway.UnreachableToken, $"{Guid.NewGuid():N}-1");

        await Should.ThrowAsync<HttpRequestException>(() => gateway.Charge(first, CancellationToken.None));

        await Should.ThrowAsync<HttpRequestException>(() => gateway.Charge(second, CancellationToken.None));
    }

    private static PaymentRequest Request(string token, string key = Key) => new(key, 9m, new PaymentToken(token));

    private static RefundRequest Refund(string chargeReference, int attempt) =>
        new($"0f8fad5bd9cb469fa16570867728950e-refund-{attempt}", attempt, chargeReference, 9m);
}
