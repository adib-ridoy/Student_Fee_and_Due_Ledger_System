using backend.Application.Errors;
using backend.Application.Services;
using backend.Contracts.Payments;
using backend.Contracts.Students;
using backend.Data;
using backend.Models;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace backend.tests;

// Exercises enrollment snapshots, payments, reversals, receipts, and concurrency against PostgreSQL.
public class LedgerWorkflowTests : IAsyncLifetime
{
    // Refuse to run destructive test cleanup against the application's development database.
    private const string RequiredTestDatabase = "student_fee_ledger_tests";
    private readonly DbContextOptions<FeeLedgerDbContext> _dbOptions;
    private readonly Guid _branchId;
    private readonly Guid _programId;
    private readonly Guid _courseId;
    private Guid _studentId;
    private bool _testDataCreated;

    // Require a separately named PostgreSQL database and unique IDs for each test instance.
    public LedgerWorkflowTests()
    {
        var connectionString =
            Environment.GetEnvironmentVariable("FEE_LEDGER_TEST_CONNECTION_STRING")
            ?? throw new InvalidOperationException(
                "Set FEE_LEDGER_TEST_CONNECTION_STRING to the dedicated test database.");
        var connection = new NpgsqlConnectionStringBuilder(connectionString);

        if (!string.Equals(connection.Database, RequiredTestDatabase, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"Integration tests require the dedicated '{RequiredTestDatabase}' database.");
        }

        _dbOptions = new DbContextOptionsBuilder<FeeLedgerDbContext>()
            .UseNpgsql(connectionString)
            .Options;

        _branchId = Guid.NewGuid();
        _programId = Guid.NewGuid();
        _courseId = Guid.NewGuid();
    }

    public async Task InitializeAsync()
    {
        await using var dbContext = CreateDbContext();

        // Keep the test schema aligned with the application by applying its real migrations.
        await dbContext.Database.MigrateAsync();

        // Branch codes are unique, so reserve an unused code for this isolated test fixture.
        var usedBranchCodes = await dbContext.Branches
            .Select(branch => branch.Code)
            .ToListAsync();
        var branchCode = Enumerable.Range(1, 99)
            .Select(value => value.ToString("D2"))
            .FirstOrDefault(candidate => !usedBranchCodes.Contains(candidate));

        if (branchCode is null)
        {
            throw new InvalidOperationException("The test database has no available branch codes.");
        }

        // Seed the minimum valid branch-program-course graph used by enrollment tests.
        var branch = new Branch
        {
            Id = _branchId,
            Name = "Ledger test branch",
            Code = branchCode
        };
        var program = new TrainingProgram
        {
            Id = _programId,
            BranchId = _branchId,
            Name = "Ledger test program"
        };
        var course = new Course
        {
            Id = _courseId,
            TrainingProgramId = _programId,
            Name = "Ledger test course",
            CurrentFee = 200
        };

        dbContext.AddRange(branch, program, course);
        await dbContext.SaveChangesAsync();
        _testDataCreated = true;

        // Enroll against a known fee and discount so tests can assert exact ledger values.
        var enrollmentService = new StudentEnrollmentService(dbContext);
        var student = await enrollmentService.EnrollAsync(
            new CreateStudentRequest
            {
                BranchId = _branchId,
                ProgramId = _programId,
                Name = "Test Student",
                Mobile = "01000000000",
                DiscountPercent = 25,
                CourseIds = [_courseId]
            },
            CancellationToken.None);

        _studentId = student.Id;
    }

    public async Task DisposeAsync()
    {
        if (!_testDataCreated)
        {
            return;
        }

        await using var dbContext = CreateDbContext();

        // Delete dependent financial and enrollment rows before their referenced parents.
        var payments = await dbContext.Payments
            .Where(payment => payment.BranchId == _branchId)
            .ToListAsync();
        var students = await dbContext.Students
            .Where(student => student.BranchId == _branchId)
            .ToListAsync();
        var studentIds = students.Select(student => student.Id).ToList();
        var studentCourses = await dbContext.StudentCourses
            .Where(studentCourse => studentIds.Contains(studentCourse.StudentId))
            .ToListAsync();
        var courses = await dbContext.Courses
            .Where(course => course.Id == _courseId)
            .ToListAsync();
        var programs = await dbContext.Programs
            .Where(program => program.Id == _programId)
            .ToListAsync();
        var branches = await dbContext.Branches
            .Where(branch => branch.Id == _branchId)
            .ToListAsync();

        dbContext.RemoveRange(payments);
        dbContext.RemoveRange(studentCourses);
        dbContext.RemoveRange(students);
        dbContext.RemoveRange(courses);
        dbContext.RemoveRange(programs);
        dbContext.RemoveRange(branches);
        await dbContext.SaveChangesAsync();
    }

    // A later catalog fee edit must not rewrite the saved fee or discount calculation.
    [Fact]
    public async Task CourseFeeChangesDoNotAlterEnrollmentSnapshots()
    {
        await using (var dbContext = CreateDbContext())
        {
            var course = await dbContext.Courses.SingleAsync(value => value.Id == _courseId);
            course.CurrentFee = 900;
            await dbContext.SaveChangesAsync();
        }

        await using var readContext = CreateDbContext();
        var ledger = await new StudentEnrollmentService(readContext)
            .GetLedgerAsync(_studentId, CancellationToken.None);

        Assert.Equal(200, ledger.TotalFeeAtEnrollment);
        Assert.Equal(25, ledger.DiscountPercent);
        Assert.Equal(50, ledger.DiscountAmount);
        Assert.Equal(150, ledger.PayableAmount);
        Assert.Equal(200, Assert.Single(ledger.Courses).FeeAtEnrollment);
    }

    // Reversal restores due, overpayment is rejected, and an already reversed payment conflicts.
    [Fact]
    public async Task ReversedPaymentsStopCountingTowardDueAndCannotBeReversedTwice()
    {
        var payment = await CreatePaymentAsync(80);
        Assert.Equal($"{await GetBranchCodeAsync()}00000001", payment.ReceiptNumber);

        await using (var dbContext = CreateDbContext())
        {
            var exception = await Assert.ThrowsAsync<LedgerException>(
                () => new PaymentService(dbContext).CreateAsync(
                    _studentId,
                    71,
                    CancellationToken.None));

            Assert.Equal(LedgerErrorCode.PaymentExceedsDue, exception.Code);
        }

        await ReverseAsync(payment.Id, "Entered against the wrong student");
        var ledger = await GetLedgerAsync();

        Assert.Equal(0, ledger.PaidAmount);
        Assert.Equal(150, ledger.DueAmount);
        Assert.NotNull(Assert.Single(ledger.Payments).ReversedAtUtc);

        await using var reverseContext = CreateDbContext();
        var repeatedReversal = await Assert.ThrowsAsync<LedgerException>(
            () => new PaymentService(reverseContext).ReverseAsync(
                payment.Id,
                "Duplicate reversal",
                CancellationToken.None));

        Assert.Equal(LedgerErrorCode.Conflict, repeatedReversal.Code);
    }

    // A reversed receipt remains consumed; a later payment gets the next sequence.
    [Fact]
    public async Task ReceiptSequenceAdvancesAndNeverReusesReversedReceipt()
    {
        var firstPayment = await CreatePaymentAsync(50);
        await ReverseAsync(firstPayment.Id, "Test receipt reversal");
        var secondPayment = await CreatePaymentAsync(50);

        Assert.Equal($"{await GetBranchCodeAsync()}00000001", firstPayment.ReceiptNumber);
        Assert.Equal($"{await GetBranchCodeAsync()}00000002", secondPayment.ReceiptNumber);
        Assert.NotEqual(firstPayment.ReceiptNumber, secondPayment.ReceiptNumber);
    }

    // Independent requests must serialize on the same student before checking due.
    [Fact]
    public async Task ConcurrentPaymentsCannotOverpayTheStudent()
    {
        var results = await Task.WhenAll(
            TryCreatePaymentAsync(100),
            TryCreatePaymentAsync(100));

        Assert.Single(results, succeeded => succeeded);

        var ledger = await GetLedgerAsync();
        Assert.Equal(100, ledger.PaidAmount);
        Assert.Equal(50, ledger.DueAmount);
    }

    // Either ordering is valid, but the final active paid amount must remain within payable.
    [Fact]
    public async Task ConcurrentPaymentAndReversalKeepTheLedgerWithinPayable()
    {
        var existingPayment = await CreatePaymentAsync(50);

        var results = await Task.WhenAll(
            TryCreatePaymentAsync(150),
            TryReverseAsync(existingPayment.Id, "Concurrent reversal"));

        Assert.True(results[1]);

        var ledger = await GetLedgerAsync();
        Assert.InRange(ledger.PaidAmount, 0, ledger.PayableAmount);
        Assert.Equal(ledger.PayableAmount - ledger.PaidAmount, ledger.DueAmount);
    }

    // Two simultaneous requests cannot both reverse the same payment.
    [Fact]
    public async Task ConcurrentReversalsOnlyReverseAPaymentOnce()
    {
        var payment = await CreatePaymentAsync(50);

        var results = await Task.WhenAll(
            TryReverseAsync(payment.Id, "First concurrent reversal"),
            TryReverseAsync(payment.Id, "Second concurrent reversal"));

        Assert.Single(results, succeeded => succeeded);

        var ledger = await GetLedgerAsync();
        Assert.Equal(0, ledger.PaidAmount);
        Assert.Equal(150, ledger.DueAmount);
        Assert.NotNull(Assert.Single(ledger.Payments).ReversedAtUtc);
    }

    // Different students share a branch counter, so its lock must prevent duplicate receipts.
    [Fact]
    public async Task ConcurrentPaymentsForDifferentStudentsGetUniqueBranchReceipts()
    {
        var secondStudent = await EnrollAdditionalStudentAsync();

        var payments = await Task.WhenAll(
            CreatePaymentForAsync(_studentId, 20),
            CreatePaymentForAsync(secondStudent.Id, 20));
        var branchCode = await GetBranchCodeAsync();

        Assert.Equal(
            new[] { $"{branchCode}00000001", $"{branchCode}00000002" },
            payments.Select(payment => payment.ReceiptNumber).OrderBy(value => value));
    }

    private FeeLedgerDbContext CreateDbContext()
    {
        // Each operation gets its own context, matching separate concurrent API requests.
        return new FeeLedgerDbContext(_dbOptions);
    }

    private async Task<PaymentResponse> CreatePaymentAsync(int amount)
    {
        // Most workflow tests use the fixture's original student.
        return await CreatePaymentForAsync(_studentId, amount);
    }

    private async Task<PaymentResponse> CreatePaymentForAsync(Guid studentId, int amount)
    {
        // Isolate each operation in a fresh context, just like separate requests.
        await using var dbContext = CreateDbContext();
        return await new PaymentService(dbContext).CreateAsync(
            studentId,
            amount,
            CancellationToken.None);
    }

    private async Task<StudentLedgerResponse> EnrollAdditionalStudentAsync()
    {
        // Uses the same branch and course to exercise receipt concurrency across students.
        await using var dbContext = CreateDbContext();
        return await new StudentEnrollmentService(dbContext).EnrollAsync(
            new CreateStudentRequest
            {
                BranchId = _branchId,
                ProgramId = _programId,
                Name = "Second test student",
                Mobile = "01000000002",
                DiscountPercent = 25,
                CourseIds = [_courseId]
            },
            CancellationToken.None);
    }

    private async Task ReverseAsync(Guid paymentId, string reason)
    {
        // Use a separate context so reversal state is read from PostgreSQL.
        await using var dbContext = CreateDbContext();
        await new PaymentService(dbContext).ReverseAsync(
            paymentId,
            reason,
            CancellationToken.None);
    }

    private async Task<bool> TryCreatePaymentAsync(int amount)
    {
        await using var dbContext = CreateDbContext();

        // Treat only the expected overpayment result as a rejected concurrent attempt.
        try
        {
            await new PaymentService(dbContext).CreateAsync(
                _studentId,
                amount,
                CancellationToken.None);
            return true;
        }
        catch (LedgerException exception) when (
            exception.Code == LedgerErrorCode.PaymentExceedsDue)
        {
            return false;
        }
    }

    private async Task<bool> TryReverseAsync(Guid paymentId, string reason)
    {
        await using var dbContext = CreateDbContext();

        // Treat only a duplicate-reversal conflict as the expected losing request.
        try
        {
            await new PaymentService(dbContext).ReverseAsync(
                paymentId,
                reason,
                CancellationToken.None);
            return true;
        }
        catch (LedgerException exception) when (
            exception.Code == LedgerErrorCode.Conflict)
        {
            return false;
        }
    }

    private async Task<StudentLedgerResponse> GetLedgerAsync()
    {
        // Read the persisted ledger instead of relying on entities tracked by another context.
        await using var dbContext = CreateDbContext();
        return await new StudentEnrollmentService(dbContext)
            .GetLedgerAsync(_studentId, CancellationToken.None);
    }

    private async Task<string> GetBranchCodeAsync()
    {
        // Derive expected receipt values from the fixture's allocated branch code.
        await using var dbContext = CreateDbContext();
        return await dbContext.Branches
            .Where(branch => branch.Id == _branchId)
            .Select(branch => branch.Code)
            .SingleAsync();
    }
}
