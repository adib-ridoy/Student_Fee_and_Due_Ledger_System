namespace backend.Contracts.Courses;

/// <summary>Represents a catalog course and its current fee.</summary>
public sealed record CourseResponse(
    Guid Id,
    Guid TrainingProgramId,
    string Name,
    int CurrentFee);
