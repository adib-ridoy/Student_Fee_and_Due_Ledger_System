namespace backend.Contracts.Branches;

/// <summary>Represents a branch and the code used in its receipt numbers.</summary>
public sealed record BranchResponse(
    Guid Id,
    string Name,
    string Code);
