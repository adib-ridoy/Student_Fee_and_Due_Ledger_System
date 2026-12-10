using System.ComponentModel.DataAnnotations;

namespace backend.Contracts.Payments;

/// <summary>Restricts payment input to a positive whole-taka amount.</summary>
public sealed record CreatePaymentRequest
{
    /// <summary>The cashier branch that receives this installment and issues its receipt.</summary>
    public Guid BranchId { get; init; }

    /// <summary>The amount to collect; it must not exceed the student's current due.</summary>
    [Range(1, int.MaxValue)]
    public int Amount { get; init; }
}
