namespace backend.Models;

// Records a student payment and, when needed, its full reversal audit details.
public class Payment
{
    public Guid Id { get; set; } = Guid.NewGuid();

    // The student and branch receiving this payment; their branch relationship is validated in the database.
    public Guid StudentId { get; set; }

    public Guid BranchId { get; set; }

    // Amount received in whole taka.
    public int Amount { get; set; }

    // The instant the payment was recorded, stored as UTC.
    public DateTime ReceivedAtUtc { get; set; }

    // Branch code plus the branch-local sequence; this number remains reserved after reversal.
    public string ReceiptNumber { get; set; } = string.Empty;

    // Null while active; set with the reason when the payment is reversed.
    public DateTime? ReversedAtUtc { get; set; }

    public string? ReversalReason { get; set; }

    // EF Core navigations to the student and branch associated with this payment.
    public Student Student { get; set; } = null!;

    public Branch Branch { get; set; } = null!;
}
