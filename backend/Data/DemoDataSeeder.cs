using System.Globalization;
using backend.Models;
using Microsoft.EntityFrameworkCore;

namespace backend.Data;

/// <summary>Creates a small fictional ledger for an explicitly requested demo environment.</summary>
public sealed class DemoDataSeeder(FeeLedgerDbContext dbContext)
{
    private static readonly Guid DemoBranchId = Guid.Parse("a2000000-0000-4000-8000-000000000001");
    private static readonly Guid DemoProgramId = Guid.Parse("a2000000-0000-4000-8000-000000000002");
    private static readonly Guid DemoCourseOneId = Guid.Parse("a2000000-0000-4000-8000-000000000003");
    private static readonly Guid DemoCourseTwoId = Guid.Parse("a2000000-0000-4000-8000-000000000004");
    private static readonly Guid DemoStudentOneId = Guid.Parse("a2000000-0000-4000-8000-000000000005");
    private static readonly Guid DemoStudentTwoId = Guid.Parse("a2000000-0000-4000-8000-000000000006");
    private static readonly Guid DemoPaymentOneId = Guid.Parse("a2000000-0000-4000-8000-000000000007");
    private static readonly Guid DemoPaymentTwoId = Guid.Parse("a2000000-0000-4000-8000-000000000008");
    private static readonly Guid DemoPaymentThreeId = Guid.Parse("a2000000-0000-4000-8000-000000000009");

    public async Task<bool> SeedAsync(CancellationToken cancellationToken = default)
    {
        // Serialize receipt-code allocation with normal branch creation and keep the whole seed atomic.
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        await dbContext.Database.ExecuteSqlRawAsync(
            "LOCK TABLE \"Branches\" IN EXCLUSIVE MODE",
            cancellationToken);

        if (await dbContext.Branches.AnyAsync(
                branch => branch.Id == DemoBranchId,
                cancellationToken))
        {
            return false;
        }

        var highestCode = await dbContext.Branches
            .OrderByDescending(branch => branch.Code)
            .Select(branch => branch.Code)
            .FirstOrDefaultAsync(cancellationToken);
        var nextCode = highestCode is null
            ? 1
            : int.Parse(highestCode, CultureInfo.InvariantCulture) + 1;

        if (nextCode > 99)
        {
            throw new InvalidOperationException(
                "Cannot seed demo data because all 99 branch receipt codes are already allocated.");
        }

        var branchCode = nextCode.ToString("D2", CultureInfo.InvariantCulture);
        var branch = new Branch
        {
            Id = DemoBranchId,
            Name = "Demo Branch",
            Code = branchCode,
            NextReceiptSequence = 4
        };
        var program = new TrainingProgram
        {
            Id = DemoProgramId,
            BranchId = DemoBranchId,
            Name = "Web Development"
        };
        var firstCourse = new Course
        {
            Id = DemoCourseOneId,
            TrainingProgramId = DemoProgramId,
            Name = "Frontend Foundations",
            CurrentFee = 12_000
        };
        var secondCourse = new Course
        {
            Id = DemoCourseTwoId,
            TrainingProgramId = DemoProgramId,
            Name = "Backend Foundations",
            CurrentFee = 8_000
        };
        var firstStudent = new Student
        {
            Id = DemoStudentOneId,
            BranchId = DemoBranchId,
            ProgramId = DemoProgramId,
            Name = "Amina Demo",
            Mobile = "0000000000",
            DiscountPercent = 10,
            TotalFeeAtEnrollment = 20_000,
            DiscountAmount = 2_000,
            PayableAmount = 18_000
        };
        var secondStudent = new Student
        {
            Id = DemoStudentTwoId,
            BranchId = DemoBranchId,
            ProgramId = DemoProgramId,
            Name = "Rafi Sample",
            Mobile = "0000000001",
            DiscountPercent = 0,
            TotalFeeAtEnrollment = 12_000,
            DiscountAmount = 0,
            PayableAmount = 12_000
        };
        var receivedAt = DateTime.UtcNow.AddMinutes(-10);

        dbContext.Branches.Add(branch);
        dbContext.Programs.Add(program);
        dbContext.Courses.AddRange(firstCourse, secondCourse);
        dbContext.Students.AddRange(firstStudent, secondStudent);
        dbContext.StudentCourses.AddRange(
            new StudentCourse
            {
                StudentId = DemoStudentOneId,
                ProgramId = DemoProgramId,
                CourseId = DemoCourseOneId,
                FeeAtEnrollment = 12_000
            },
            new StudentCourse
            {
                StudentId = DemoStudentOneId,
                ProgramId = DemoProgramId,
                CourseId = DemoCourseTwoId,
                FeeAtEnrollment = 8_000
            },
            new StudentCourse
            {
                StudentId = DemoStudentTwoId,
                ProgramId = DemoProgramId,
                CourseId = DemoCourseOneId,
                FeeAtEnrollment = 12_000
            });
        dbContext.Payments.AddRange(
            new Payment
            {
                Id = DemoPaymentOneId,
                StudentId = DemoStudentOneId,
                BranchId = DemoBranchId,
                Amount = 5_000,
                ReceiptNumber = $"{branchCode}00000001",
                ReceivedAtUtc = receivedAt
            },
            new Payment
            {
                Id = DemoPaymentTwoId,
                StudentId = DemoStudentOneId,
                BranchId = DemoBranchId,
                Amount = 2_000,
                ReceiptNumber = $"{branchCode}00000002",
                ReceivedAtUtc = receivedAt.AddMinutes(2),
                ReversedAtUtc = receivedAt.AddMinutes(4),
                ReversalBranchId = DemoBranchId,
                ReversalReason = "Demo reversal for report examples"
            },
            new Payment
            {
                Id = DemoPaymentThreeId,
                StudentId = DemoStudentTwoId,
                BranchId = DemoBranchId,
                Amount = 4_000,
                ReceiptNumber = $"{branchCode}00000003",
                ReceivedAtUtc = receivedAt.AddMinutes(5)
            });

        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return true;
    }
}
