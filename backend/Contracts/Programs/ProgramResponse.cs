using backend.Contracts.Courses;

namespace backend.Contracts.Programs;

/// <summary>Represents a program together with its current course catalog.</summary>
public sealed record ProgramResponse(
    Guid Id,
    Guid BranchId,
    string BranchName,
    string Name,
    IReadOnlyList<CourseResponse> Courses);
