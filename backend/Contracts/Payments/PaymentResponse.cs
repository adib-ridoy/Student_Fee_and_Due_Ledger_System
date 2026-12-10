namespace backend.Contracts.Payments;

/// <summary>Returns the receipt and audit state without exposing persistence entities.</summary>
/// <param name="Id">The payment identifier.</param>
/// <param name="StudentId">The student whose ledger received the payment.</param>
/// <param name="BranchId">The branch whose counter received payment and issued the receipt.</param>
/// <param name="BranchName">The name of the branch that received payment.</param>
/// <param name="Amount">The whole-taka amount received.</param>
/// <param name="ReceiptNumber">The branch-coded, 10-digit receipt number.</param>
/// <param name="ReceivedAtUtc">The time the payment was received, in UTC.</param>
/// <param name="ReversalBranchId">The branch that processed the reversal, or null while active.</param>
/// <param name="ReversalBranchName">The name of the reversal branch, or null while active.</param>
/// <param name="ReversedAtUtc">The reversal time in UTC, or null when active.</param>
/// <param name="ReversalReason">The saved reason, or null when active.</param>
public sealed record PaymentResponse(
    Guid Id,
    Guid StudentId,
    Guid BranchId,
    string BranchName,
    int Amount,
    string ReceiptNumber,
    DateTimeOffset ReceivedAtUtc,
    Guid? ReversalBranchId,
    string? ReversalBranchName,
    DateTimeOffset? ReversedAtUtc,
    string? ReversalReason);
