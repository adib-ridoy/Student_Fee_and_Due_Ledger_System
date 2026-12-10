namespace backend.Contracts.Students;

/// <summary>Returns enrollment snapshots and the student's current payment balance.</summary>
/// <param name="Id">The student's ledger identifier.</param>
/// <param name="BranchId">The branch that owns this enrollment.</param>
/// <param name="BranchName">The name of the enrollment branch.</param>
/// <param name="ProgramId">The program selected at enrollment.</param>
/// <param name="Name">The student's name.</param>
/// <param name="Mobile">The student's contact mobile number.</param>
/// <param name="DiscountPercent">The discount percentage saved at enrollment.</param>
/// <param name="TotalFeeAtEnrollment">The sum of selected course fees when the student enrolled.</param>
/// <param name="DiscountAmount">The whole-taka discount calculated at enrollment.</param>
/// <param name="PayableAmount">The fixed enrollment total after discount.</param>
/// <param name="PaidAmount">The sum of payments that have not been reversed.</param>
/// <param name="DueAmount">The current payable amount minus active payments.</param>
/// <param name="Courses">Selected courses with their enrollment-time fee snapshots.</param>
/// <param name="Payments">Payment history, including reversed payments for audit purposes.</param>
public sealed record StudentLedgerResponse(
    Guid Id,
    Guid BranchId,
    string BranchName,
    Guid ProgramId,
    string Name,
    string Mobile,
    decimal DiscountPercent,
    int TotalFeeAtEnrollment,
    int DiscountAmount,
    int PayableAmount,
    long PaidAmount,
    long DueAmount,
    IReadOnlyList<StudentCourseResponse> Courses,
    IReadOnlyList<StudentPaymentResponse> Payments);

/// <summary>Describes one selected course and the fee preserved for this enrollment.</summary>
/// <param name="CourseId">The selected course identifier.</param>
/// <param name="CourseName">The course name at the time the ledger is read.</param>
/// <param name="FeeAtEnrollment">The course fee copied when the student enrolled.</param>
public sealed record StudentCourseResponse(
    Guid CourseId,
    string CourseName,
    int FeeAtEnrollment);

/// <summary>Describes a payment record and its optional reversal audit details.</summary>
/// <param name="Id">The payment identifier.</param>
/// <param name="BranchId">The branch that received this payment.</param>
/// <param name="BranchName">The name of the branch that received this payment.</param>
/// <param name="Amount">The whole-taka amount received.</param>
/// <param name="ReceiptNumber">The branch-coded, 10-digit receipt number.</param>
/// <param name="ReceivedAtUtc">The time the payment was received, in UTC.</param>
/// <param name="ReversalBranchId">The branch that processed the reversal, or null while active.</param>
/// <param name="ReversalBranchName">The name of the reversal branch, or null while active.</param>
/// <param name="ReversedAtUtc">The reversal time in UTC, or null when active.</param>
/// <param name="ReversalReason">The saved reason, or null when active.</param>
public sealed record StudentPaymentResponse(
    Guid Id,
    Guid BranchId,
    string BranchName,
    int Amount,
    string ReceiptNumber,
    DateTimeOffset ReceivedAtUtc,
    Guid? ReversalBranchId,
    string? ReversalBranchName,
    DateTimeOffset? ReversedAtUtc,
    string? ReversalReason);
