namespace backend.Models;

// Holds a program's current course fee for future student enrollments.
public class Course
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid TrainingProgramId { get; set; }

    public string Name { get; set; } = string.Empty;

    public int CurrentFee { get; set; }

    public TrainingProgram Program { get; set; } = null!;

    public List<StudentCourse> StudentCourses { get; set; } = [];
}
