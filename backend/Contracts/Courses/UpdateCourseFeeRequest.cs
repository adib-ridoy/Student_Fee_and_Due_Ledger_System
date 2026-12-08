using System.ComponentModel.DataAnnotations;

namespace backend.Contracts.Courses;

/// <summary>Payload for changing the current fee charged to future enrollments.</summary>
public sealed record UpdateCourseFeeRequest
{
    /// <summary>The replacement positive whole-taka course fee.</summary>
    [Range(1, int.MaxValue)]
    public int CurrentFee { get; init; }
}
