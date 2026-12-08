using backend.Contracts.Students;

namespace backend.Application.Services;

/// <summary>Defines student enrollment creation and ledger query operations.</summary>
public interface IStudentEnrollmentService
{
    Task<StudentLedgerResponse> EnrollAsync(
        CreateStudentRequest request,
        CancellationToken cancellationToken);

    Task<StudentLedgerResponse> GetLedgerAsync(
        Guid studentId,
        CancellationToken cancellationToken);

    Task<StudentListPageResponse> GetPageAsync(
        int page,
        int pageSize,
        Guid? branchId,
        string? search,
        CancellationToken cancellationToken);
}
