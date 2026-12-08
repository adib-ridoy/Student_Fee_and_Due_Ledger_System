namespace backend.Models;

// Captures the student's enrollment and immutable fee calculation.
public class Student
{
    public Guid Id { get; set; } = Guid.NewGuid();

    // Enrollment must belong to a program offered by this same branch.
    public Guid BranchId { get; set; }

    public Guid ProgramId { get; set; }

    public string Name { get; set; } = string.Empty;

    public string Mobile { get; set; } = string.Empty;

    // Percentage applied to the combined enrollment fees; valid values are from 0 through 100.
    public decimal DiscountPercent { get; set; }

    // Fee total and calculated amounts are captured at enrollment so catalog price changes do not alter this student's balance.
    public int TotalFeeAtEnrollment { get; set; }

    public int DiscountAmount { get; set; }

    public int PayableAmount { get; set; }

    // EF Core navigations to the enrollment's branch, program, selected courses, and payment history.
    public Branch Branch { get; set; } = null!;

    public TrainingProgram Program { get; set; } = null!;

    public List<StudentCourse> Courses { get; set; } = [];

    public List<Payment> Payments { get; set; } = [];
}
