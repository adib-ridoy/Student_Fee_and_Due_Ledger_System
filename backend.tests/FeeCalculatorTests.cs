using backend.Application.Errors;
using backend.Application.Services;

namespace backend.tests;

// Covers discount boundaries, rounding, and invalid fee inputs.
public class FeeCalculatorTests
{
    // Checks that the combined fee, rather than each course separately, is discounted.
    [Theory]
    [InlineData(0, 0, 200)]
    [InlineData(25, 50, 150)]
    [InlineData(100, 200, 0)]
    public void CalculatesDiscountFromCombinedCourseFees(
        decimal discountPercent,
        int expectedDiscount,
        int expectedPayable)
    {
        var result = FeeCalculator.Calculate([80, 120], discountPercent);

        Assert.Equal(200, result.TotalFee);
        Assert.Equal(expectedDiscount, result.DiscountAmount);
        Assert.Equal(expectedPayable, result.PayableAmount);
    }

    // Documents the chosen rule for an exact half-taka discount result.
    [Fact]
    public void RoundsHalfTakaAwayFromZero()
    {
        var result = FeeCalculator.Calculate([1], 50m);

        Assert.Equal(1, result.DiscountAmount);
        Assert.Equal(0, result.PayableAmount);
    }

    // Rejects values outside the allowed range and values the database cannot preserve exactly.
    [Theory]
    [InlineData(-1)]
    [InlineData(100.01)]
    [InlineData(12.345)]
    public void RejectsOutOfRangeOrOverPrecisionDiscount(decimal discountPercent)
    {
        var exception = Assert.Throws<LedgerException>(
            () => FeeCalculator.Calculate([100], discountPercent));

        Assert.Equal(LedgerErrorCode.InvalidRequest, exception.Code);
    }

    // Enrollment cannot produce a fee breakdown without valid, positive-fee courses.
    [Fact]
    public void RejectsEmptyOrNonPositiveCourseFees()
    {
        Assert.Throws<LedgerException>(() => FeeCalculator.Calculate([], 0));
        Assert.Throws<LedgerException>(() => FeeCalculator.Calculate([0], 0));
    }
}
