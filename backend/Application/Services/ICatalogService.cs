using backend.Contracts.Branches;
using backend.Contracts.Courses;
using backend.Contracts.Programs;

namespace backend.Application.Services;

/// <summary>Provides branch, program, and course catalog use cases.</summary>
public interface ICatalogService
{
    Task<BranchResponse> CreateBranchAsync(
        CreateBranchRequest request,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<BranchResponse>> GetBranchesAsync(CancellationToken cancellationToken);

    Task<BranchResponse?> GetBranchAsync(Guid branchId, CancellationToken cancellationToken);

    Task<ProgramResponse> CreateProgramAsync(
        CreateProgramRequest request,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<ProgramResponse>> GetProgramsAsync(CancellationToken cancellationToken);

    Task<ProgramResponse?> GetProgramAsync(Guid programId, CancellationToken cancellationToken);

    Task<CourseResponse> UpdateCourseFeeAsync(
        Guid courseId,
        UpdateCourseFeeRequest request,
        CancellationToken cancellationToken);
}
