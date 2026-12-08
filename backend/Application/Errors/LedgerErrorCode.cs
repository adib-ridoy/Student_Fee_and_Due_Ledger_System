namespace backend.Application.Errors;

// Categorizes expected business failures for consistent HTTP responses.
public enum LedgerErrorCode
{
    // The request is structurally valid but violates an input or enrollment rule.
    InvalidRequest,

    // A requested student, program, branch, or payment does not exist.
    NotFound,

    // The operation conflicts with current state, such as reversing twice.
    Conflict,

    // The payment is valid, but its amount is greater than the current due.
    PaymentExceedsDue
}
