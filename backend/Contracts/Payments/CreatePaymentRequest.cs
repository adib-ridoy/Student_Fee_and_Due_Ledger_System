using System.ComponentModel.DataAnnotations;

namespace backend.Contracts.Payments;

/// <summary>Restricts payment input to a positive whole-taka amount.</summary>
public sealed record CreatePaymentRequest
{
    /// <summary>The amount to collect; it must not exceed the student's current due.</summary>
    [Range(1, int.MaxValue)]
    public int Amount { get; init; }
}
