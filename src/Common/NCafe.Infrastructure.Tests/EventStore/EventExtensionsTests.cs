using System.Diagnostics;
using System.Text;
using NCafe.Infrastructure.EventStore;
using Shouldly;

namespace NCafe.Infrastructure.Tests.EventStore;

public sealed class EventExtensionsTests
{
    private const string TraceId = "0af7651916cd43dd8448eb211c80319c";
    private const string SpanId = "b7ad6b7169203331";

    [Fact]
    public void ReadTraceParent_ValidMetadata_ReturnsRemoteRecordedContext()
    {
        var metadata = Encoding.UTF8.GetBytes($$"""{"EventClrTypeName":"X","$traceId":"{{TraceId}}","$spanId":"{{SpanId}}"}""");

        var context = EventExtensions.ReadTraceParent(metadata);

        context.TraceId.ToHexString().ShouldBe(TraceId);
        context.SpanId.ToHexString().ShouldBe(SpanId);
        context.IsRemote.ShouldBeTrue();
        context.TraceFlags.ShouldBe(ActivityTraceFlags.Recorded);
    }

    // Metadata is outside data: every malformed input gives default, and nothing throws.
    [Theory]
    [InlineData("""{"EventClrTypeName":"X"}""")]
    [InlineData("""{"$traceId":42,"$spanId":"b7ad6b7169203331"}""")]
    [InlineData("""{"$traceId":"0af7651916cd43dd8448eb211c80319c","$spanId":true}""")]
    [InlineData("""{"$traceId":null,"$spanId":"b7ad6b7169203331"}""")]
    [InlineData("""{"$traceId":"zz","$spanId":"b7ad6b7169203331"}""")]
    [InlineData("""{"$traceId":"0AF7651916CD43DD8448EB211C80319C","$spanId":"b7ad6b7169203331"}""")]
    [InlineData("""{"$traceId":"0af7651916cd43dd8448eb211c80319","$spanId":"b7ad6b7169203331"}""")]
    [InlineData("""{"$traceId":"00000000000000000000000000000000","$spanId":"b7ad6b7169203331"}""")]
    [InlineData("""{"$traceId":"0af7651916cd43dd8448eb211c80319c","$spanId":"0000000000000000"}""")]
    [InlineData("""[]""")]
    [InlineData("""not json""")]
    [InlineData("""{"$traceId":"\ud800","$spanId":"b7ad6b7169203331"}""")]
    public void ReadTraceParent_MalformedMetadata_ReturnsDefault(string metadata)
    {
        EventExtensions.ReadTraceParent(Encoding.UTF8.GetBytes(metadata)).ShouldBe(default);
    }
}
