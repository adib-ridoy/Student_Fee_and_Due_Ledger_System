using System.ComponentModel.DataAnnotations;

namespace backend.Contracts.Students;

/// <summary>Describes the enrollment fields a cashier is allowed to submit.</summary>
public sealed record CreateStudentRequest
{
    /// <summary>Identifies the branch where the student is enrolling.</summary>
    [Required]
    public Guid BranchId { get; init; }

    /// <summary>Identifies a program that belongs to the selected branch.</summary>
    [Required]
    public Guid ProgramId { get; init; }

    /// <summary>The student's name; leading and trailing whitespace is removed.</summary>
    [Required]
    [StringLength(160)]
    public string Name { get; init; } = string.Empty;

    /// <summary>The student's contact mobile number.</summary>
    [Required]
    [StringLength(32)]
    public string Mobile { get; init; } = string.Empty;

    /// <summary>Discount percentage from 0 to 100, with at most two decimal places.</summary>
    [Range(typeof(decimal), "0", "100")]
    public decimal DiscountPercent { get; init; }

    /// <summary>One or more distinct course IDs from the selected program.</summary>
    [Required]
    [MinLength(1)]
    public List<Guid> CourseIds { get; init; } = [];
}
