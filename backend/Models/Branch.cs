namespace backend.Models;

// Represents a training location and owns its program and receipt sequence.
public class Branch
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public string Name { get; set; } = string.Empty;

    // The branch's two-digit receipt prefix; together with the sequence it forms a 10-digit receipt.
    public string Code { get; set; } = string.Empty;

    // The next branch-local receipt suffix. Payment transactions allocate and advance it without reuse.
    public int NextReceiptSequence { get; set; } = 1;

    // EF Core relationship collections for the programs, students, and payments owned by this branch.
    public List<TrainingProgram> Programs { get; set; } = [];

    public List<Student> Students { get; set; } = [];

    public List<Payment> Payments { get; set; } = [];
}
