using System.Data.Common;
using System.Globalization;
using backend.Application.Errors;
using backend.Contracts.Payments;
using backend.Data;
using backend.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace backend.Application.Services;

// Serializes a student's payment ledger and allocates branch-scoped receipts.
public sealed class PaymentService(FeeLedgerDbContext dbContext) : IPaymentService
{
    private const int MaximumReceiptSequence = 99_999_999;

    public async Task<PaymentResponse> CreateAsync(
        Guid studentId,
        Guid collectionBranchId,
        int amount,
        CancellationToken cancellationToken)
    {
        // Keep malformed amounts out of the transaction and out of the ledger.
        if (amount <= 0)
        {
            throw new LedgerException(
                LedgerErrorCode.InvalidRequest,
                "Payment amount must be a positive whole-taka amount.");
        }

        if (collectionBranchId == Guid.Empty)
        {
            throw new LedgerException(LedgerErrorCode.InvalidRequest, "A collection branch must be selected.");
        }

        // Lock the student before calculating due so concurrent requests serialize on this ledger.
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

        var student = await LockStudentAsync(studentId, cancellationToken);
        if (student is null)
        {
            throw new LedgerException(LedgerErrorCode.NotFound, "Student was not found.");
        }

        // Recalculate from active payments after acquiring the lock; never trust a client-supplied due.
        var paidAmount = await dbContext.Payments
            .Where(payment => payment.StudentId == studentId && payment.ReversedAtUtc == null)
            .SumAsync(payment => (long?)payment.Amount, cancellationToken) ?? 0;
        var dueAmount = student.PayableAmount - paidAmount;

        if (amount > dueAmount)
        {
            throw new LedgerException(
                LedgerErrorCode.PaymentExceedsDue,
                "Payment amount cannot exceed the student's current due.");
        }

        // Lock the branch counter separately because different students may pay at once.
        var branch = await LockBranchAsync(collectionBranchId, cancellationToken);
        if (branch is null)
        {
            throw new LedgerException(LedgerErrorCode.NotFound, "Collection branch was not found.");
        }

        if (branch.NextReceiptSequence > MaximumReceiptSequence)
        {
            throw new LedgerException(
                LedgerErrorCode.Conflict,
                "This branch has exhausted its receipt number sequence.");
        }

        // Allocate and advance the branch sequence in this transaction to prevent duplicate receipts.
        var receiptNumber = string.Concat(
            branch.Code,
            branch.NextReceiptSequence.ToString("D8", CultureInfo.InvariantCulture));
        branch.NextReceiptSequence++;

        var payment = new Payment
        {
            StudentId = student.Id,
            BranchId = branch.Id,
            Branch = branch,
            Amount = amount,
            ReceiptNumber = receiptNumber,
            ReceivedAtUtc = DateTime.UtcNow
        };

        dbContext.Payments.Add(payment);
        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return ToResponse(payment);
    }

    public async Task<PaymentResponse> ReverseAsync(
        Guid paymentId,
        Guid reversalBranchId,
        string reason,
        CancellationToken cancellationToken)
    {
        // Validate the audit reason before opening a database transaction.
        if (string.IsNullOrWhiteSpace(reason))
        {
            throw new LedgerException(
                LedgerErrorCode.InvalidRequest,
                "A non-blank reversal reason is required.");
        }

        if (reversalBranchId == Guid.Empty)
        {
            throw new LedgerException(LedgerErrorCode.InvalidRequest, "A reversal branch must be selected.");
        }

        // Resolve the owning student first; the payment is reloaded after that student's row is locked.
        var paymentStudentId = await dbContext.Payments
            .AsNoTracking()
            .Where(payment => payment.Id == paymentId)
            .Select(payment => (Guid?)payment.StudentId)
            .SingleOrDefaultAsync(cancellationToken);

        if (paymentStudentId is null)
        {
            throw new LedgerException(LedgerErrorCode.NotFound, "Payment was not found.");
        }

        var normalizedReason = reason.Trim();

        // Use the same student lock as payment creation to serialize all ledger mutations.
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

        var student = await LockStudentAsync(paymentStudentId.Value, cancellationToken);
        if (student is null)
        {
            throw new LedgerException(LedgerErrorCode.NotFound, "Student was not found.");
        }

        // Reload inside the transaction so a concurrent reversal cannot be accepted twice.
        var payment = await dbContext.Payments
            .Include(value => value.Branch)
            .SingleOrDefaultAsync(value => value.Id == paymentId, cancellationToken);

        if (payment is null)
        {
            throw new LedgerException(LedgerErrorCode.NotFound, "Payment was not found.");
        }

        if (payment.ReversedAtUtc is not null)
        {
            throw new LedgerException(
                LedgerErrorCode.Conflict,
                "This payment has already been reversed.");
        }

        var reversalBranch = await dbContext.Branches
            .SingleOrDefaultAsync(value => value.Id == reversalBranchId, cancellationToken);
        if (reversalBranch is null)
        {
            throw new LedgerException(LedgerErrorCode.NotFound, "Reversal branch was not found.");
        }

        payment.ReversedAtUtc = DateTime.UtcNow;
        payment.ReversalBranchId = reversalBranch.Id;
        payment.ReversalBranch = reversalBranch;
        payment.ReversalReason = normalizedReason;

        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return ToResponse(payment);
    }

    // Provides a read-only receipt lookup for clients and POST Location headers.
    public async Task<PaymentResponse?> GetAsync(
        Guid paymentId,
        CancellationToken cancellationToken)
    {
        // Project the payment without loading EF relationships or exposing persistence entities.
        var payment = await dbContext.Payments
            .AsNoTracking()
            .Include(value => value.Branch)
            .Include(value => value.ReversalBranch)
            .SingleOrDefaultAsync(value => value.Id == paymentId, cancellationToken);

        return payment is null ? null : ToResponse(payment);
    }

    private async Task<Student?> LockStudentAsync(
        Guid studentId,
        CancellationToken cancellationToken)
    {
        // PostgreSQL holds this row lock until the surrounding transaction commits or rolls back.
        var exists = await ExecuteLockQueryAsync(
            "SELECT \"Id\" FROM \"Students\" WHERE \"Id\" = @id FOR UPDATE",
            studentId,
            cancellationToken);

        return exists
            ? await dbContext.Students.SingleOrDefaultAsync(
                student => student.Id == studentId,
                cancellationToken)
            : null;
    }

    private async Task<Branch?> LockBranchAsync(
        Guid branchId,
        CancellationToken cancellationToken)
    {
        // Serialize receipt allocation across payments from different students in this branch.
        var exists = await ExecuteLockQueryAsync(
            "SELECT \"Id\" FROM \"Branches\" WHERE \"Id\" = @id FOR UPDATE",
            branchId,
            cancellationToken);

        return exists
            ? await dbContext.Branches.SingleOrDefaultAsync(
                branch => branch.Id == branchId,
                cancellationToken)
            : null;
    }

    private async Task<bool> ExecuteLockQueryAsync(
        string commandText,
        Guid id,
        CancellationToken cancellationToken)
    {
        // Execute parameterized FOR UPDATE SQL on the active EF transaction.
        await using var command = CreateLockCommand(commandText, id);
        return await command.ExecuteScalarAsync(cancellationToken) is not null;
    }

    private DbCommand CreateLockCommand(string commandText, Guid id)
    {
        // Attach the key as a parameter so row-lock SQL never interpolates user input.
        var command = dbContext.Database.GetDbConnection().CreateCommand();
        command.CommandText = commandText;
        command.Transaction = dbContext.Database.CurrentTransaction!.GetDbTransaction();

        var parameter = command.CreateParameter();
        parameter.ParameterName = "id";
        parameter.Value = id;
        command.Parameters.Add(parameter);

        return command;
    }

    private static PaymentResponse ToResponse(Payment payment)
    {
        // Return only the payment fields clients need, not the EF entity graph.
        return new PaymentResponse(
            payment.Id,
            payment.StudentId,
            payment.BranchId,
            payment.Branch.Name,
            payment.Amount,
            payment.ReceiptNumber,
            AsUtcOffset(payment.ReceivedAtUtc),
            payment.ReversalBranchId,
            payment.ReversalBranch?.Name,
            payment.ReversedAtUtc is null
                ? null
                : AsUtcOffset(payment.ReversedAtUtc.Value),
            payment.ReversalReason);
    }

    private static DateTimeOffset AsUtcOffset(DateTime value)
    {
        // Database timestamps are UTC; expose the offset explicitly in API JSON.
        return new DateTimeOffset(DateTime.SpecifyKind(value, DateTimeKind.Utc));
    }
}
