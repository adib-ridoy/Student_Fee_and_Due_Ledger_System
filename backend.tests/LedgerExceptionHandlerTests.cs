using backend.Application.Errors;
using Microsoft.AspNetCore.Http;

namespace backend.tests;

// Verifies expected ledger errors map to the specified HTTP statuses.
public class LedgerExceptionHandlerTests
{
    // Each expected domain failure must map to the API status defined by the specification.
    [Theory]
    [InlineData(LedgerErrorCode.InvalidRequest, StatusCodes.Status400BadRequest)]
    [InlineData(LedgerErrorCode.NotFound, StatusCodes.Status404NotFound)]
    [InlineData(LedgerErrorCode.Conflict, StatusCodes.Status409Conflict)]
    [InlineData(LedgerErrorCode.PaymentExceedsDue, StatusCodes.Status422UnprocessableEntity)]
    public async Task MapsKnownLedgerErrors(
        LedgerErrorCode errorCode,
        int expectedStatusCode)
    {
        // Use an isolated HTTP context so the handler's status and body can be checked directly.
        var context = new DefaultHttpContext();
        await using var responseBody = new MemoryStream();
        context.Response.Body = responseBody;

        var handled = await new LedgerExceptionHandler().TryHandleAsync(
            context,
            new LedgerException(errorCode, "Test failure."),
            CancellationToken.None);

        // The serialized problem body confirms this was handled as a client-visible error.
        Assert.True(handled);
        Assert.Equal(expectedStatusCode, context.Response.StatusCode);
        Assert.StartsWith(
            "application/problem+json",
            context.Response.ContentType,
            StringComparison.OrdinalIgnoreCase);
        Assert.True(responseBody.Length > 0);
    }
}
