namespace backend.Models;

// Holds a program's current course fee for future student enrollments.
public class Course
{
    public Guid Id { get; set; } = Guid.NewGuid();

    // Identifies the program that offers this course.
    public Guid TrainingProgramId { get; set; }

    public string Name { get; set; } = string.Empty;

    // Current catalog price, used only when calculating fees for new enrollments.
    public int CurrentFee { get; set; }

    // EF Core navigation to the owning program.
    public TrainingProgram Program { get; set; } = null!;

    // Enrollment records keep each student's fee snapshot when this course is selected.
    public List<StudentCourse> StudentCourses { get; set; } = [];
}
