namespace backend.Application.Errors;

// Represents a known ledger rule failure that the API can safely report.
public sealed class LedgerException(LedgerErrorCode code, string message) : Exception(message)
{
    // Keeps business failure meaning independent from HTTP status codes.
    public LedgerErrorCode Code { get; } = code;
}
