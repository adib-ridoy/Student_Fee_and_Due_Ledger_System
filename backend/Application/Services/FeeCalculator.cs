using backend.Application.Errors;

namespace backend.Application.Services;

// Calculates enrollment charges using whole-taka, midpoint-away-from-zero rounding.
public static class FeeCalculator
{
    // Produces the immutable enrollment totals from the selected courses' current fees.
    public static FeeBreakdown Calculate(IEnumerable<int> courseFees, decimal discountPercent)
    {
        ArgumentNullException.ThrowIfNull(courseFees);

        // Enforce the business-rule range before calculating any totals.
        if (discountPercent is < 0 or > 100)
        {
            throw new LedgerException(
                LedgerErrorCode.InvalidRequest,
                "Discount percent must be between 0 and 100.");
        }

        // Match the database's percentage precision so values are not silently rounded on save.
        if (decimal.Round(discountPercent, 2, MidpointRounding.AwayFromZero) != discountPercent)
        {
            throw new LedgerException(
                LedgerErrorCode.InvalidRequest,
                "Discount percent can have at most two decimal places.");
        }

        // Accumulate in a wider type before checking the amount that the ledger can persist.
        long totalFee = 0;
        var courseCount = 0;

        foreach (var courseFee in courseFees)
        {
            if (courseFee <= 0)
            {
                throw new LedgerException(
                    LedgerErrorCode.InvalidRequest,
                    "Every selected course must have a positive fee.");
            }

            totalFee = checked(totalFee + courseFee);
            courseCount++;
        }

        if (courseCount == 0)
        {
            throw new LedgerException(
                LedgerErrorCode.InvalidRequest,
                "At least one course must be selected.");
        }

        if (totalFee > int.MaxValue)
        {
            throw new LedgerException(
                LedgerErrorCode.InvalidRequest,
                "The combined course fee exceeds the supported amount.");
        }

        // Round half-taka discounts away from zero so the result is always a whole taka.
        var discountAmount = decimal.ToInt32(decimal.Round(
            totalFee * discountPercent / 100m,
            0,
            MidpointRounding.AwayFromZero));
        var totalFeeAmount = checked((int)totalFee);

        return new FeeBreakdown(
            totalFeeAmount,
            discountAmount,
            totalFeeAmount - discountAmount);
    }
}
