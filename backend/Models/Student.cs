namespace backend.Models;

// Captures the student's enrollment and immutable fee calculation.
public class Student
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid BranchId { get; set; }

    public Guid ProgramId { get; set; }

    public string Name { get; set; } = string.Empty;

    public string Mobile { get; set; } = string.Empty;

    public decimal DiscountPercent { get; set; }

    public int TotalFeeAtEnrollment { get; set; }

    public int DiscountAmount { get; set; }

    public int PayableAmount { get; set; }

    public Branch Branch { get; set; } = null!;

    public TrainingProgram Program { get; set; } = null!;

    public List<StudentCourse> Courses { get; set; } = [];

    public List<Payment> Payments { get; set; } = [];
}
