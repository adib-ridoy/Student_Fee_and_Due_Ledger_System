using backend.Application.Errors;
using backend.Contracts.Students;
using backend.Data;
using backend.Models;
using Microsoft.EntityFrameworkCore;

namespace backend.Application.Services;

// Coordinates enrollment snapshots and student-ledger reads.
public sealed class StudentEnrollmentService(FeeLedgerDbContext dbContext)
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
            .Include(value => value.Courses)
                .ThenInclude(studentCourse => studentCourse.Course)
            .Include(value => value.Payments)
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
                    payment.Amount,
                    payment.ReceiptNumber,
                    payment.ReceivedAtUtc,
                    payment.ReversedAtUtc,
                    payment.ReversalReason))
                .ToList());
    }
}
