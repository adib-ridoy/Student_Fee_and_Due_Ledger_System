using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;

namespace backend.Application.Errors;

// Converts known ledger failures into safe, stable HTTP problem responses.
public sealed class LedgerExceptionHandler : IExceptionHandler
{
    // Handles only expected ledger failures; unrelated exceptions remain available to other handlers.
    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext,
        Exception exception,
        CancellationToken cancellationToken)
    {
        // Returning false lets ASP.NET's remaining exception handling process unexpected failures.
        if (exception is not LedgerException ledgerException)
        {
            return false;
        }

        // Translate application error categories at the API boundary, not inside business services.
        var (statusCode, title) = ledgerException.Code switch
        {
            LedgerErrorCode.InvalidRequest => (StatusCodes.Status400BadRequest, "Invalid request"),
            LedgerErrorCode.NotFound => (StatusCodes.Status404NotFound, "Resource not found"),
            LedgerErrorCode.Conflict => (StatusCodes.Status409Conflict, "Conflict"),
            LedgerErrorCode.PaymentExceedsDue =>
                (StatusCodes.Status422UnprocessableEntity, "Payment exceeds due"),
            _ => throw new ArgumentOutOfRangeException(nameof(ledgerException.Code))
        };

        // Return a standard problem response with a safe message suitable for the caller.
        httpContext.Response.StatusCode = statusCode;
        await httpContext.Response.WriteAsJsonAsync(
            new ProblemDetails
            {
                Type = "about:blank",
                Status = statusCode,
                Title = title,
                Detail = ledgerException.Message,
                Instance = httpContext.Request.Path
            },
            options: null,
            contentType: "application/problem+json",
            cancellationToken: cancellationToken);

        return true;
    }
}
