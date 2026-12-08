namespace backend.Contracts.Students;

/// <summary>One page of student balances with the total number of matching enrollments.</summary>
public sealed record StudentListPageResponse(
    IReadOnlyList<StudentListItemResponse> Items,
    int Page,
    int PageSize,
    long TotalCount);

/// <summary>Summarizes an enrollment and its current active paid amount and due.</summary>
public sealed record StudentListItemResponse(
    Guid Id,
    Guid BranchId,
    string BranchName,
    Guid ProgramId,
    string ProgramName,
    string Name,
    string Mobile,
    decimal DiscountPercent,
    int PayableAmount,
    long PaidAmount,
    long DueAmount);
