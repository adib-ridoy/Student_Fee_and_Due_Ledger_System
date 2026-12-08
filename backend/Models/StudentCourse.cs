namespace backend.Models;

// Preserves the course fee charged when the student enrolled.
public class StudentCourse
{
    public Guid StudentId { get; set; }

    public Guid ProgramId { get; set; }

    public Guid CourseId { get; set; }

    public int FeeAtEnrollment { get; set; }

    public Student Student { get; set; } = null!;

    public Course Course { get; set; } = null!;
}
