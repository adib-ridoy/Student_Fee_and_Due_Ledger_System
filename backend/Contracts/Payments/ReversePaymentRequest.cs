using System.ComponentModel.DataAnnotations;

namespace backend.Contracts.Payments;

// Requires a cashier-provided reason when reversing a full payment.
public class ReversePaymentRequest
{
    /// <summary>A non-blank explanation retained with the payment's reversal audit data.</summary>
    [Required]
    [StringLength(500)]
    public string Reason { get; init; } = string.Empty;
}
