using backend.Application.Errors;
using backend.Contracts.Reports;
using backend.Data;
using Microsoft.EntityFrameworkCore;

namespace backend.Application.Services;

/// <summary>Builds branch collection reports using the documented Bangladesh calendar day.</summary>
public sealed class DailyCollectionService(FeeLedgerDbContext dbContext) : IDailyCollectionService
{
    private const string ReportTimeZoneId = "Asia/Dhaka";

    public async Task<DailyCollectionResponse> GetAsync(
        Guid branchId,
        DateOnly date,
        CancellationToken cancellationToken)
    {
        if (date == DateOnly.MaxValue)
        {
            throw new LedgerException(
                LedgerErrorCode.InvalidRequest,
                "The report date is outside the supported range.");
        }

        var branch = await dbContext.Branches
            .AsNoTracking()
            .Where(value => value.Id == branchId)
            .Select(value => new { value.Id, value.Name })
            .SingleOrDefaultAsync(cancellationToken);

        if (branch is null)
        {
            throw new LedgerException(LedgerErrorCode.NotFound, "Branch was not found.");
        }

        // Convert Dhaka midnights to UTC; the half-open interval assigns exact midnight to one day only.
        var timeZone = TimeZoneInfo.FindSystemTimeZoneById(ReportTimeZoneId);
        var localStart = date.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        var localEnd = date.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);
        var startUtc = TimeZoneInfo.ConvertTimeToUtc(localStart, timeZone);
        var endUtc = TimeZoneInfo.ConvertTimeToUtc(localEnd, timeZone);

        // Report receipts under the branch that collected them, even if reversed later.
        var paymentRows = await dbContext.Payments
            .AsNoTracking()
            .Where(payment =>
                payment.BranchId == branchId &&
                payment.ReceivedAtUtc >= startUtc &&
                payment.ReceivedAtUtc < endUtc)
            .OrderBy(payment => payment.ReceivedAtUtc)
            .Select(payment => new
            {
                payment.Id,
                payment.ReceiptNumber,
                payment.Amount,
                payment.ReceivedAtUtc
            })
            .ToListAsync(cancellationToken);
        var payments = paymentRows
            .Select(payment => new CollectionPaymentResponse(
                payment.Id,
                payment.ReceiptNumber,
                payment.Amount,
                AsUtcOffset(payment.ReceivedAtUtc)))
            .ToList();

        // Reversals belong to the branch that processed them and remain a separate negative component.
        var reversalRows = await dbContext.Payments
            .AsNoTracking()
            .Where(payment =>
                payment.ReversalBranchId == branchId &&
                payment.ReversedAtUtc.HasValue &&
                payment.ReversedAtUtc.Value >= startUtc &&
                payment.ReversedAtUtc.Value < endUtc)
            .OrderBy(payment => payment.ReversedAtUtc)
            .Select(payment => new
            {
                payment.Id,
                payment.ReceiptNumber,
                payment.Amount,
                ReversedAtUtc = payment.ReversedAtUtc!.Value,
                Reason = payment.ReversalReason!
            })
            .ToListAsync(cancellationToken);
        var reversals = reversalRows
            .Select(reversal => new CollectionReversalResponse(
                reversal.Id,
                reversal.ReceiptNumber,
                reversal.Amount,
                AsUtcOffset(reversal.ReversedAtUtc),
                reversal.Reason))
            .ToList();

        // Net collection reflects events processed on this day, not the current active state of receipts.
        var grossReceivedAmount = payments.Sum(payment => payment.Amount);
        var reversedAmount = reversals.Sum(reversal => reversal.Amount);

        return new DailyCollectionResponse(
            branch.Id,
            branch.Name,
            date,
            ReportTimeZoneId,
            grossReceivedAmount,
            reversedAmount,
            grossReceivedAmount - reversedAmount,
            payments.Count,
            reversals.Count,
            payments,
            reversals);
    }

    private static DateTimeOffset AsUtcOffset(DateTime value)
    {
        // The entity stores UTC instants; include the explicit offset in the API response.
        return new DateTimeOffset(DateTime.SpecifyKind(value, DateTimeKind.Utc));
    }
}
