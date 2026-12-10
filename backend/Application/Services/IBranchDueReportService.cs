using backend.Contracts.Reports;

namespace backend.Application.Services;

/// <summary>Defines current outstanding-due reports for a branch.</summary>
public interface IBranchDueReportService
{
    Task<BranchDueReportResponse> GetAsync(
        Guid branchId,
        CancellationToken cancellationToken);
}
