using System.ComponentModel.DataAnnotations;

namespace backend.Contracts.Branches;

/// <summary>Payload for creating a branch and assigning its receipt prefix.</summary>
public sealed record CreateBranchRequest
{
    /// <summary>The display name for this branch.</summary>
    [Required]
    [StringLength(120)]
    public string Name { get; init; } = string.Empty;
}
