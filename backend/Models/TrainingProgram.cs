namespace backend.Models;

// Groups the courses offered by one branch.
public class TrainingProgram
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid BranchId { get; set; }

    public string Name { get; set; } = string.Empty;

    public Branch Branch { get; set; } = null!;

    public List<Course> Courses { get; set; } = [];

    public List<Student> Students { get; set; } = [];
}
