namespace backend.Models;

// Records a student payment and, when needed, its full reversal audit details.
public class Payment
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid StudentId { get; set; }

    public Guid BranchId { get; set; }

    public int Amount { get; set; }

    public DateTime ReceivedAtUtc { get; set; }

    public string ReceiptNumber { get; set; } = string.Empty;

    public DateTime? ReversedAtUtc { get; set; }

    public string? ReversalReason { get; set; }

    public Student Student { get; set; } = null!;

    public Branch Branch { get; set; } = null!;
}
