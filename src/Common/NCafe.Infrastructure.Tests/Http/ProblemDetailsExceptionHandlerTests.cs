using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using NCafe.Core.Exceptions;
using NCafe.Infrastructure.Http;
using NCafe.Infrastructure.Tests.MessageBrokers;
using Shouldly;

namespace NCafe.Infrastructure.Tests.Http;

public sealed class ProblemDetailsExceptionHandlerTests
{
    [Fact]
    public async Task VersionConflict_HasTheVersionConflictType()
    {
        var id = Guid.NewGuid();

        var (status, problem) = await Handle(new AggregateConflictException(typeof(ProblemDetailsExceptionHandlerTests), id));

        status.ShouldBe(StatusCodes.Status409Conflict);
        problem.GetProperty("type").GetString().ShouldBe("/problems/version-conflict");
        problem.GetProperty("detail").GetString().ShouldBe($"ProblemDetailsExceptionHandlerTests '{id}' was changed by someone else.");
    }

    [Fact]
    public async Task DomainConflict_KeepsTheDefaultType()
    {
        var (status, problem) = await Handle(new TestDomainException());

        status.ShouldBe(StatusCodes.Status409Conflict);
        problem.GetProperty("type").GetString().ShouldBe("https://tools.ietf.org/html/rfc9110#section-15.5.10");
        problem.GetProperty("detail").GetString().ShouldBe("Test domain failure.");
    }

    private static async Task<(int Status, JsonElement Problem)> Handle(Exception exception)
    {
        await using var services = new ServiceCollection().AddLogging().AddProblemDetails().BuildServiceProvider();
        var context = new DefaultHttpContext { RequestServices = services };
        context.Request.Headers.Accept = "application/json";
        using var body = new MemoryStream();
        context.Response.Body = body;
        var handler = new ProblemDetailsExceptionHandler(services.GetRequiredService<IProblemDetailsService>());

        (await handler.TryHandleAsync(context, exception, CancellationToken.None)).ShouldBeTrue();

        body.Position = 0;
        using var document = await JsonDocument.ParseAsync(body);
        return (context.Response.StatusCode, document.RootElement.Clone());
    }
}
