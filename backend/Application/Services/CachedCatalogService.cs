using backend.Contracts.Branches;
using backend.Contracts.Courses;
using backend.Contracts.Programs;

namespace backend.Application.Services;

/// <summary>Adds cache-aside behavior to the two catalog list queries.</summary>
public sealed class CachedCatalogService(CatalogService catalog, RedisCatalogCache cache) : ICatalogService
{
    public async Task<BranchResponse> CreateBranchAsync(CreateBranchRequest request, CancellationToken cancellationToken)
    {
        var branch = await catalog.CreateBranchAsync(request, cancellationToken);
        await cache.InvalidateAsync("branches");
        return branch;
    }

    public Task<IReadOnlyList<BranchResponse>> GetBranchesAsync(CancellationToken cancellationToken) =>
        cache.GetOrCreateAsync("branches", catalog.GetBranchesAsync, cancellationToken);

    public Task<BranchResponse?> GetBranchAsync(Guid branchId, CancellationToken cancellationToken) =>
        catalog.GetBranchAsync(branchId, cancellationToken);

    public async Task<ProgramResponse> CreateProgramAsync(CreateProgramRequest request, CancellationToken cancellationToken)
    {
        var program = await catalog.CreateProgramAsync(request, cancellationToken);
        await cache.InvalidateAsync("programs");
        return program;
    }

    public Task<IReadOnlyList<ProgramResponse>> GetProgramsAsync(CancellationToken cancellationToken) =>
        cache.GetOrCreateAsync("programs", catalog.GetProgramsAsync, cancellationToken);

    public Task<ProgramResponse?> GetProgramAsync(Guid programId, CancellationToken cancellationToken) =>
        catalog.GetProgramAsync(programId, cancellationToken);

    public async Task<CourseResponse> UpdateCourseFeeAsync(
        Guid courseId,
        UpdateCourseFeeRequest request,
        CancellationToken cancellationToken)
    {
        var course = await catalog.UpdateCourseFeeAsync(courseId, request, cancellationToken);
        await cache.InvalidateAsync("programs");
        return course;
    }
}
