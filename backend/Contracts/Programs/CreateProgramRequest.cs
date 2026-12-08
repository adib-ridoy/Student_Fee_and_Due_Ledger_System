using System.ComponentModel.DataAnnotations;

namespace backend.Contracts.Programs;

/// <summary>Payload for creating a program and its initial course catalog.</summary>
public sealed record CreateProgramRequest
{
    /// <summary>The branch that will own the new program.</summary>
    [Required]
    public Guid BranchId { get; init; }

    /// <summary>The program's name, unique within its branch.</summary>
    [Required]
    [StringLength(160)]
    public string Name { get; init; } = string.Empty;

    /// <summary>At least one course and its current fee must be supplied at creation.</summary>
    [Required]
    [MinLength(1)]
    public IReadOnlyList<CreateProgramCourseRequest> Courses { get; init; } = [];
}

/// <summary>Describes a course to add while creating a program.</summary>
public sealed record CreateProgramCourseRequest
{
    /// <summary>The course's name, unique within the new program.</summary>
    [Required]
    [StringLength(160)]
    public string Name { get; init; } = string.Empty;

    /// <summary>The positive whole-taka catalog fee used for future enrollments.</summary>
    [Range(1, int.MaxValue)]
    public int CurrentFee { get; init; }
}
