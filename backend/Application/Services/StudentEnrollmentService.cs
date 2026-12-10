using backend.Application.Errors;
using backend.Contracts.Students;
using backend.Data;
using backend.Models;
using Microsoft.EntityFrameworkCore;

namespace backend.Application.Services;

// Coordinates enrollment snapshots and student-ledger reads.
public sealed class StudentEnrollmentService(FeeLedgerDbContext dbContext) : IStudentEnrollmentService
{
    // Validates the chosen branch/program/course combination and persists the fee snapshot.
    public async Task<StudentLedgerResponse> EnrollAsync(
        CreateStudentRequest request,
        CancellationToken cancellationToken)
    {
        // Reject empty or repeated selections before reading courses from the database.
        if (request.BranchId == Guid.Empty || request.ProgramId == Guid.Empty)
        {
            throw new LedgerException(
                LedgerErrorCode.InvalidRequest,
                "A branch and program must be selected.");
        }

        if (request.CourseIds.Count == 0)
        {
            throw new LedgerException(
                LedgerErrorCode.InvalidRequest,
                "At least one course must be selected.");
        }

        if (request.CourseIds.Distinct().Count() != request.CourseIds.Count)
        {
            throw new LedgerException(
                LedgerErrorCode.InvalidRequest,
                "A course cannot be selected more than once.");
        }

        // A program is valid only when it belongs to the branch selected for this enrollment.
        var programExists = await dbContext.Programs
            .AsNoTracking()
            .AnyAsync(
                program => program.Id == request.ProgramId && program.BranchId == request.BranchId,
                cancellationToken);

        if (!programExists)
        {
            throw new LedgerException(
                LedgerErrorCode.NotFound,
                "The selected program was not found in the selected branch.");
        }

        // Load only courses from that program; comparing counts also detects unknown course IDs.
        var courses = await dbContext.Courses
            .AsNoTracking()
            .Where(course =>
                course.TrainingProgramId == request.ProgramId &&
                request.CourseIds.Contains(course.Id))
            .ToDictionaryAsync(course => course.Id, cancellationToken);

        if (courses.Count != request.CourseIds.Count)
        {
            throw new LedgerException(
                LedgerErrorCode.InvalidRequest,
                "Every selected course must belong to the selected program.");
        }

        // Calculate from current fees once, then persist those same fees for future history reads.
        var selectedCourses = request.CourseIds.Select(courseId => courses[courseId]).ToList();
        var breakdown = FeeCalculator.Calculate(
            selectedCourses.Select(course => course.CurrentFee),
            request.DiscountPercent);

        var student = new Student
        {
            BranchId = request.BranchId,
            ProgramId = request.ProgramId,
            Name = request.Name.Trim(),
            Mobile = request.Mobile.Trim(),
            DiscountPercent = request.DiscountPercent,
            TotalFeeAtEnrollment = breakdown.TotalFee,
            DiscountAmount = breakdown.DiscountAmount,
            PayableAmount = breakdown.PayableAmount,
            Courses = selectedCourses.Select(course => new StudentCourse
            {
                ProgramId = request.ProgramId,
                CourseId = course.Id,
                FeeAtEnrollment = course.CurrentFee
            }).ToList()
        };

        // EF Core saves the student and its course snapshots in one database transaction.
        dbContext.Students.Add(student);
        await dbContext.SaveChangesAsync(cancellationToken);

        return await GetLedgerAsync(student.Id, cancellationToken);
    }

    public async Task<StudentLedgerResponse> GetLedgerAsync(
        Guid studentId,
        CancellationToken cancellationToken)
    {
        // Load the historical course and payment records needed to build a complete ledger view.
        var student = await dbContext.Students
            .AsNoTracking()
            // Joining both collections multiplies course rows by payment rows; split them into separate queries.
            .AsSplitQuery()
            .Include(value => value.Branch)
            .Include(value => value.Courses)
                .ThenInclude(studentCourse => studentCourse.Course)
            .Include(value => value.Payments)
                .ThenInclude(payment => payment.Branch)
            .Include(value => value.Payments)
                .ThenInclude(payment => payment.ReversalBranch)
            .SingleOrDefaultAsync(value => value.Id == studentId, cancellationToken);

        if (student is null)
        {
            throw new LedgerException(LedgerErrorCode.NotFound, "Student was not found.");
        }

        // Reversed payments remain visible in history but do not reduce the current due.
        var paidAmount = student.Payments
            .Where(payment => payment.ReversedAtUtc is null)
            .Sum(payment => (long)payment.Amount);
        var dueAmount = student.PayableAmount - paidAmount;

        if (dueAmount < 0)
        {
            throw new InvalidOperationException(
                "The student's active payments exceed the enrollment payable amount.");
        }

        // Map entities explicitly so EF navigation properties never become part of the API contract.
        return new StudentLedgerResponse(
            student.Id,
            student.BranchId,
            student.Branch.Name,
            student.ProgramId,
            student.Name,
            student.Mobile,
            student.DiscountPercent,
            student.TotalFeeAtEnrollment,
            student.DiscountAmount,
            student.PayableAmount,
            paidAmount,
            dueAmount,
            student.Courses
                .Select(studentCourse => new StudentCourseResponse(
                    studentCourse.CourseId,
                    studentCourse.Course.Name,
                    studentCourse.FeeAtEnrollment))
                .ToList(),
            student.Payments
                .OrderByDescending(payment => payment.ReceivedAtUtc)
                .Select(payment => new StudentPaymentResponse(
                    payment.Id,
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
                    payment.ReversalReason))
                .ToList());
    }

    // Returns a bounded student page and calculates due using only payments still active.
    public async Task<StudentListPageResponse> GetPageAsync(
        int page,
        int pageSize,
        Guid? branchId,
        string? search,
        CancellationToken cancellationToken)
    {
        if (page < 1 || pageSize is < 1 or > 100)
        {
            throw new LedgerException(
                LedgerErrorCode.InvalidRequest,
                "Page must be positive and pageSize must be between 1 and 100.");
        }

        var skip = (long)(page - 1) * pageSize;
        if (skip > int.MaxValue)
        {
            throw new LedgerException(
                LedgerErrorCode.InvalidRequest,
                "The requested student page is out of range.");
        }

        if (branchId == Guid.Empty)
        {
            throw new LedgerException(LedgerErrorCode.InvalidRequest, "Branch ID is invalid.");
        }

        if (branchId.HasValue &&
            !await dbContext.Branches.AnyAsync(branch => branch.Id == branchId.Value, cancellationToken))
        {
            throw new LedgerException(LedgerErrorCode.NotFound, "Branch was not found.");
        }

        var normalizedSearch = search?.Trim();
        if (normalizedSearch?.Length > 100)
        {
            throw new LedgerException(
                LedgerErrorCode.InvalidRequest,
                "Search text must be 100 characters or fewer.");
        }

        // Apply branch and name/mobile filters before counting or paging, so search spans all pages.
        var query = dbContext.Students.AsNoTracking();
        if (branchId.HasValue)
        {
            query = query.Where(student => student.BranchId == branchId.Value);
        }

        if (!string.IsNullOrEmpty(normalizedSearch))
        {
            var escapedSearch = normalizedSearch
                .Replace("\\", "\\\\", StringComparison.Ordinal)
                .Replace("%", "\\%", StringComparison.Ordinal)
                .Replace("_", "\\_", StringComparison.Ordinal);
            var pattern = $"%{escapedSearch}%";
            query = query.Where(student =>
                EF.Functions.ILike(student.Name, pattern) ||
                EF.Functions.ILike(student.Mobile, pattern));
        }

        // Count separately so the client can show paging controls without loading every student.
        var totalCount = await query.LongCountAsync(cancellationToken);
        var students = await query
            .OrderBy(student => student.Name)
            .ThenBy(student => student.Id)
            .Skip((int)skip)
            .Take(pageSize)
            .Select(student => new
            {
                student.Id,
                student.BranchId,
                BranchName = student.Branch.Name,
                student.ProgramId,
                ProgramName = student.Program.Name,
                student.Name,
                student.Mobile,
                student.DiscountPercent,
                student.PayableAmount
            })
            .ToListAsync(cancellationToken);

        // Aggregate only the selected students, excluding reversals from their current balance.
        var studentIds = students.Select(student => student.Id).ToArray();
        var paidAmounts = await dbContext.Payments
            .AsNoTracking()
            .Where(payment =>
                studentIds.Contains(payment.StudentId) &&
                payment.ReversedAtUtc == null)
            .GroupBy(payment => payment.StudentId)
            .Select(group => new
            {
                StudentId = group.Key,
                Amount = group.Sum(payment => (long)payment.Amount)
            })
            .ToDictionaryAsync(value => value.StudentId, value => value.Amount, cancellationToken);

        var items = students.Select(student =>
        {
            var paidAmount = paidAmounts.GetValueOrDefault(student.Id);
            return new StudentListItemResponse(
                student.Id,
                student.BranchId,
                student.BranchName,
                student.ProgramId,
                student.ProgramName,
                student.Name,
                student.Mobile,
                student.DiscountPercent,
                student.PayableAmount,
                paidAmount,
                student.PayableAmount - paidAmount);
        }).ToList();

        return new StudentListPageResponse(items, page, pageSize, totalCount);
    }

    private static DateTimeOffset AsUtcOffset(DateTime value)
    {
        // Database timestamps are UTC; expose the offset explicitly in API JSON.
        return new DateTimeOffset(DateTime.SpecifyKind(value, DateTimeKind.Utc));
    }
}
