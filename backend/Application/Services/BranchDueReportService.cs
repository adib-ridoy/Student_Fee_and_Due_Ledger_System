using System.Data;
using backend.Application.Errors;
using backend.Contracts.Reports;
using backend.Data;
using Microsoft.EntityFrameworkCore;

namespace backend.Application.Services;

/// <summary>Builds branch due reports from enrollment snapshots and active payments.</summary>
public sealed class BranchDueReportService(FeeLedgerDbContext dbContext) : IBranchDueReportService
{
    public async Task<BranchDueReportResponse> GetAsync(
        Guid branchId,
        CancellationToken cancellationToken)
    {
        // Keep the branch and both aggregate queries on one database snapshot during concurrent payments.
        await using var transaction = await dbContext.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var branch = await dbContext.Branches
            .AsNoTracking()
            .Where(value => value.Id == branchId)
            .Select(value => new { value.Id, value.Name })
            .SingleOrDefaultAsync(cancellationToken);

        if (branch is null)
        {
            throw new LedgerException(LedgerErrorCode.NotFound, "Branch was not found.");
        }

        // Sum enrollment-time payable amounts and count every enrolled student, including fully paid students.
        var enrollmentTotals = await dbContext.Students
            .AsNoTracking()
            .Where(student => student.BranchId == branchId)
            .GroupBy(student => new
            {
                student.ProgramId,
                ProgramName = student.Program.Name
            })
            .Select(group => new
            {
                group.Key.ProgramId,
                group.Key.ProgramName,
                StudentCount = group.Count(),
                TotalPayable = group.Sum(student => (long)student.PayableAmount)
            })
            .OrderBy(program => program.ProgramName)
            .ThenBy(program => program.ProgramId)
            .ToListAsync(cancellationToken);

        // Group by enrollment program, not cashier branch; reversed payments no longer reduce due.
        var activePaymentTotals = await dbContext.Payments
            .AsNoTracking()
            .Where(payment =>
                payment.ReversedAtUtc == null &&
                payment.Student.BranchId == branchId)
            .GroupBy(payment => payment.Student.ProgramId)
            .Select(group => new
            {
                ProgramId = group.Key,
                TotalPaid = group.Sum(payment => (long)payment.Amount)
            })
            .ToDictionaryAsync(program => program.ProgramId, program => program.TotalPaid, cancellationToken);

        // Merge only the small program-level aggregates in memory; no student or payment rows are loaded.
        var programs = enrollmentTotals
            .Select(program => new ProgramDueSummaryResponse(
                program.ProgramId,
                program.ProgramName,
                program.StudentCount,
                program.TotalPayable - activePaymentTotals.GetValueOrDefault(program.ProgramId)))
            .ToList();

        await transaction.CommitAsync(cancellationToken);

        return new BranchDueReportResponse(
            branch.Id,
            branch.Name,
            programs.Sum(program => program.StudentCount),
            programs.Sum(program => program.TotalDue),
            programs);
    }
}
