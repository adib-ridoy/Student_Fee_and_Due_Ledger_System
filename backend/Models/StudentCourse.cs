namespace backend.Models;

// Preserves the course fee charged when the student enrolled.
public class StudentCourse
{
    // Together with CourseId, identifies the selected course and enforces program consistency.
    public Guid StudentId { get; set; }

    public Guid ProgramId { get; set; }

    public Guid CourseId { get; set; }

    // Snapshot of the course catalog fee at enrollment; later price edits do not change it.
    public int FeeAtEnrollment { get; set; }

    // EF Core navigations to the student and selected catalog course.
    public Student Student { get; set; } = null!;

    public Course Course { get; set; } = null!;
}
