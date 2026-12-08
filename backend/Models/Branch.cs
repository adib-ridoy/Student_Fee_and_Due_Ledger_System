namespace backend.Models;

// Represents a training location and owns its program and receipt sequence.
public class Branch
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public string Name { get; set; } = string.Empty;

    public string Code { get; set; } = string.Empty;

    public int NextReceiptSequence { get; set; } = 1;

    public List<TrainingProgram> Programs { get; set; } = [];

    public List<Student> Students { get; set; } = [];

    public List<Payment> Payments { get; set; } = [];
}
