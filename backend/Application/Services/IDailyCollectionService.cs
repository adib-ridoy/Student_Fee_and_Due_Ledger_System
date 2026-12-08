using backend.Contracts.Reports;

namespace backend.Application.Services;

/// <summary>Defines branch collection reports for a local calendar date.</summary>
public interface IDailyCollectionService
{
    Task<DailyCollectionResponse> GetAsync(
        Guid branchId,
        DateOnly date,
        CancellationToken cancellationToken);
}
