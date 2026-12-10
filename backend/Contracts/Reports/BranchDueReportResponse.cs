namespace backend.Contracts.Reports;

/// <summary>Summarizes current outstanding balances for enrollments at one branch.</summary>
/// <param name="BranchId">The enrollment branch included in the report.</param>
/// <param name="BranchName">The name of the enrollment branch.</param>
/// <param name="StudentCount">The number of students enrolled at the branch, including fully paid students.</param>
/// <param name="TotalDue">The sum of current outstanding balances, in whole taka.</param>
/// <param name="Programs">Outstanding balances grouped by program.</param>
public sealed record BranchDueReportResponse(
    Guid BranchId,
    string BranchName,
    int StudentCount,
    long TotalDue,
    IReadOnlyList<ProgramDueSummaryResponse> Programs);

/// <summary>Summarizes current outstanding balances for students in one program.</summary>
/// <param name="ProgramId">The program identifier.</param>
/// <param name="ProgramName">The program name.</param>
/// <param name="StudentCount">The number of students enrolled in the program at this branch.</param>
/// <param name="TotalDue">The sum of those students' current outstanding balances, in whole taka.</param>
public sealed record ProgramDueSummaryResponse(
    Guid ProgramId,
    string ProgramName,
    int StudentCount,
    long TotalDue);
