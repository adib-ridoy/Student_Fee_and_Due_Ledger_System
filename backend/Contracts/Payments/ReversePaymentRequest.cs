using System.ComponentModel.DataAnnotations;

namespace backend.Contracts.Payments;

/// <summary>Requires a cashier-provided reason when reversing a full payment.</summary>
public sealed record ReversePaymentRequest
{
    /// <summary>The branch processing this reversal for its daily cash reconciliation.</summary>
    public Guid BranchId { get; init; }

    /// <summary>A non-blank explanation retained with the payment's reversal audit data.</summary>
    [Required]
    [StringLength(500)]
    public string Reason { get; init; } = string.Empty;
}
