namespace backend.Application.Services;

// Holds the immutable total, discount, and payable values calculated at enrollment.
public sealed record FeeBreakdown(int TotalFee, int DiscountAmount, int PayableAmount);
