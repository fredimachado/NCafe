using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using NCafe.Core.Exceptions;

namespace NCafe.Infrastructure.Http;

internal sealed class ProblemDetailsExceptionHandler(IProblemDetailsService problemDetailsService) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        if (StatusCodeFor(exception) is not { } statusCode)
        {
            // The middleware logs the exception and writes a 500 problem without detail.
            return false;
        }

        httpContext.Response.StatusCode = statusCode;
        await problemDetailsService.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            Exception = exception,
            ProblemDetails = { Status = statusCode, Detail = exception.Message },
        });

        // Preserve the mapped status when the client's Accept header precludes a JSON body.
        return true;
    }

    private static int? StatusCodeFor(Exception exception) => exception switch
    {
        NotFoundException => StatusCodes.Status404NotFound,
        ConflictException or AggregateConflictException => StatusCodes.Status409Conflict,
        InvalidInputException => StatusCodes.Status400BadRequest,
        BadHttpRequestException badRequest => badRequest.StatusCode,
        _ => null,
    };
}
