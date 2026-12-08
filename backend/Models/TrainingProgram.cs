namespace backend.Models;

// Groups the courses offered by one branch.
public class TrainingProgram
{
    public Guid Id { get; set; } = Guid.NewGuid();

    // A program is owned by one branch; this also scopes program names and courses to that branch.
    public Guid BranchId { get; set; }

    public string Name { get; set; } = string.Empty;

    // EF Core navigations to the owning branch, its offered courses, and enrolled students.
    public Branch Branch { get; set; } = null!;

    public List<Course> Courses { get; set; } = [];

    public List<Student> Students { get; set; } = [];
}
