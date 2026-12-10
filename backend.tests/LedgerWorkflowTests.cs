using System.Diagnostics;
using backend.Application.Errors;
using backend.Application.Services;
using backend.Contracts.Branches;
using backend.Contracts.Courses;
using backend.Contracts.Payments;
using backend.Contracts.Programs;
using backend.Contracts.Students;
using backend.Data;
using backend.Models;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit.Abstractions;

namespace backend.tests;

// Exercises enrollment snapshots, payments, reversals, receipts, and concurrency against PostgreSQL.
public class LedgerWorkflowTests : IAsyncLifetime
{
    // Refuse to run destructive test cleanup against the application's development database.
    private const string RequiredTestDatabase = "student_fee_ledger_tests";
    private const int LoadTestPaymentCount = 200;
    private const int LoadTestMaximumConcurrency = 8;
    private static readonly TimeSpan LoadTestMaximumDuration = TimeSpan.FromMinutes(1);
    private readonly ITestOutputHelper _output;
    private readonly DbContextOptions<FeeLedgerDbContext> _dbOptions;
    private readonly Guid _branchId;
    private readonly Guid _programId;
    private readonly Guid _courseId;
    private readonly List<Guid> _additionalBranchIds = [];
    private readonly List<Guid> _additionalProgramIds = [];
    private readonly List<Guid> _additionalCourseIds = [];
    private Guid _studentId;
    private bool _testDataCreated;

    // Require a separately named PostgreSQL database and unique IDs for each test instance.
    public LedgerWorkflowTests(ITestOutputHelper output)
    {
        _output = output;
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

        // Apply the real migrations once; HTTP and service test classes share this schema.
        await LedgerTestDatabase.EnsureMigratedAsync(dbContext);

        // Use the same branch-table lock as the API while reserving a fixture receipt prefix.
        await using var transaction = await dbContext.Database.BeginTransactionAsync();
        await dbContext.Database.ExecuteSqlRawAsync("LOCK TABLE \"Branches\" IN EXCLUSIVE MODE");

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
        await transaction.CommitAsync();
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
        // Include secondary fixture branches used by branch-isolation report tests.
        var fixtureBranchIds = _additionalBranchIds.Append(_branchId).ToArray();
        var payments = await dbContext.Payments
            .Where(payment => fixtureBranchIds.Contains(payment.BranchId))
            .ToListAsync();
        var additionalBranches = await dbContext.Branches
            .Where(branch => _additionalBranchIds.Contains(branch.Id))
            .ToListAsync();
        var students = await dbContext.Students
            .Where(student => fixtureBranchIds.Contains(student.BranchId))
            .ToListAsync();
        var studentIds = students.Select(student => student.Id).ToList();
        var studentCourses = await dbContext.StudentCourses
            .Where(studentCourse => studentIds.Contains(studentCourse.StudentId))
            .ToListAsync();
        var courses = await dbContext.Courses
            .Where(course => course.Id == _courseId || _additionalCourseIds.Contains(course.Id))
            .ToListAsync();
        var programs = await dbContext.Programs
            .Where(program => program.Id == _programId || _additionalProgramIds.Contains(program.Id))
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
        dbContext.RemoveRange(additionalBranches);
        await dbContext.SaveChangesAsync();
    }

    // A later catalog fee edit must not rewrite the saved fee or discount calculation.
    [Fact]
    public async Task CourseFeeChangesDoNotAlterEnrollmentSnapshots()
    {
        await using (var dbContext = CreateDbContext())
        {
            await new CatalogService(dbContext).UpdateCourseFeeAsync(
                _courseId,
                new UpdateCourseFeeRequest { CurrentFee = 900 },
                CancellationToken.None);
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

    // Branch creation serializes code allocation and returns a unique two-digit receipt prefix.
    [Fact]
    public async Task BranchCreationAllocatesNextUnusedReceiptCode()
    {
        async Task<BranchResponse> CreateBranchAsync(string name)
        {
            await using var dbContext = CreateDbContext();
            return await new CatalogService(dbContext).CreateBranchAsync(
                new CreateBranchRequest { Name = name },
                CancellationToken.None);
        }

        var responses = await Task.WhenAll(
            CreateBranchAsync("Additional test branch one"),
            CreateBranchAsync("Additional test branch two"));
        _additionalBranchIds.AddRange(responses.Select(response => response.Id));

        Assert.All(responses, response => Assert.Matches("^[0-9]{2}$", response.Code));
        Assert.Equal(2, responses.Select(response => response.Code).Distinct().Count());
        var existingCode = await GetBranchCodeAsync();
        Assert.All(responses, response => Assert.NotEqual(existingCode, response.Code));
    }

    // A program is created with its courses, and both are returned with current catalog fees.
    [Fact]
    public async Task ProgramCreationReturnsItsCourseCatalog()
    {
        await using var dbContext = CreateDbContext();
        var response = await new CatalogService(dbContext).CreateProgramAsync(
            new CreateProgramRequest
            {
                BranchId = _branchId,
                Name = "Additional test program",
                Courses =
                [
                    new CreateProgramCourseRequest
                    {
                        Name = "Additional test course",
                        CurrentFee = 750
                    }
                ]
            },
            CancellationToken.None);
        _additionalProgramIds.Add(response.Id);
        _additionalCourseIds.Add(Assert.Single(response.Courses).Id);

        Assert.Equal("Ledger test branch", response.BranchName);
        Assert.Equal(750, Assert.Single(response.Courses).CurrentFee);
    }

    // Student list balances are based on active payments and do not count a reversed receipt.
    [Fact]
    public async Task StudentPageShowsCurrentPaidAmountAndDue()
    {
        var payment = await CreatePaymentAsync(60);
        await ReverseAsync(payment.Id, "Restore the test student's due.");

        await using var dbContext = CreateDbContext();
        var page = await new StudentEnrollmentService(dbContext)
            .GetPageAsync(1, 50, _branchId, "test student", CancellationToken.None);
        var student = Assert.Single(page.Items, item => item.Id == _studentId);

        Assert.Equal(0, student.PaidAmount);
        Assert.Equal(150, student.DueAmount);
        Assert.True(page.TotalCount >= 1);

        var noMatch = await new StudentEnrollmentService(dbContext)
            .GetPageAsync(1, 50, _branchId, "no matching student", CancellationToken.None);
        Assert.Empty(noMatch.Items);
        Assert.Equal(0, noMatch.TotalCount);
    }

    // Dhaka midnight boundaries classify receipts and reversals by their own event dates.
    [Fact]
    public async Task DailyCollectionUsesDhakaDatesAndKeepsLaterReversalOnItsOwnDay()
    {
        var crossDayPayment = await CreatePaymentAsync(60);
        await ReverseAsync(crossDayPayment.Id, "Test a next-day collection reversal.");
        var sameDayPayment = await CreatePaymentAsync(60);
        await ReverseAsync(sameDayPayment.Id, "Test a same-day collection reversal.");

        // Pin both event timestamps so the test always covers exact Dhaka midnight boundaries.
        await using (var updateContext = CreateDbContext())
        {
            var crossDayRecord = await updateContext.Payments
                .SingleAsync(payment => payment.Id == crossDayPayment.Id);
            crossDayRecord.ReceivedAtUtc = new DateTime(2026, 4, 4, 17, 59, 59, DateTimeKind.Utc);
            crossDayRecord.ReversedAtUtc = new DateTime(2026, 4, 4, 18, 0, 0, DateTimeKind.Utc);

            var sameDayRecord = await updateContext.Payments
                .SingleAsync(payment => payment.Id == sameDayPayment.Id);
            sameDayRecord.ReceivedAtUtc = new DateTime(2026, 4, 5, 18, 0, 0, DateTimeKind.Utc);
            sameDayRecord.ReversedAtUtc = new DateTime(2026, 4, 5, 18, 1, 0, DateTimeKind.Utc);

            await updateContext.SaveChangesAsync();
        }

        await using var dbContext = CreateDbContext();
        var reportService = new DailyCollectionService(dbContext);

        // 17:59:59 UTC is 23:59:59 in Dhaka; the later reversal is exactly next-day midnight.
        var receiptDay = await reportService.GetAsync(
            _branchId,
            new DateOnly(2026, 4, 4),
            CancellationToken.None);
        Assert.Equal("Asia/Dhaka", receiptDay.TimeZone);
        Assert.Equal(60, receiptDay.GrossReceivedAmount);
        Assert.Equal(0, receiptDay.ReversedAmount);
        Assert.Equal(60, receiptDay.NetCollectionAmount);
        Assert.Equal(crossDayPayment.Id, Assert.Single(receiptDay.Payments).PaymentId);
        Assert.Empty(receiptDay.ReversalEvents);

        var laterReversalDay = await reportService.GetAsync(
            _branchId,
            new DateOnly(2026, 4, 5),
            CancellationToken.None);
        Assert.Equal(0, laterReversalDay.GrossReceivedAmount);
        Assert.Equal(60, laterReversalDay.ReversedAmount);
        Assert.Equal(-60, laterReversalDay.NetCollectionAmount);
        Assert.Empty(laterReversalDay.Payments);
        Assert.Equal(crossDayPayment.Id, Assert.Single(laterReversalDay.ReversalEvents).PaymentId);

        // A receipt exactly at Dhaka midnight belongs to the new day; its same-day reversal nets to zero.
        var sameDay = await reportService.GetAsync(
            _branchId,
            new DateOnly(2026, 4, 6),
            CancellationToken.None);
        Assert.Equal(60, sameDay.GrossReceivedAmount);
        Assert.Equal(60, sameDay.ReversedAmount);
        Assert.Equal(0, sameDay.NetCollectionAmount);
        Assert.Equal(sameDayPayment.Id, Assert.Single(sameDay.Payments).PaymentId);
        Assert.Equal(sameDayPayment.Id, Assert.Single(sameDay.ReversalEvents).PaymentId);
    }

    // A report must exclude both other branches and this branch's payments from other dates.
    [Fact]
    public async Task DailyCollectionIsScopedToRequestedBranchAndDate()
    {
        Guid otherBranchStudentId;
        Guid otherBranchId;
        await using (var setupContext = CreateDbContext())
        {
            var catalogService = new CatalogService(setupContext);
            var otherBranch = await catalogService.CreateBranchAsync(
                new CreateBranchRequest { Name = "Collection isolation branch" },
                CancellationToken.None);
            otherBranchId = otherBranch.Id;
            _additionalBranchIds.Add(otherBranch.Id);

            var program = await catalogService.CreateProgramAsync(
                new CreateProgramRequest
                {
                    BranchId = otherBranch.Id,
                    Name = "Collection isolation program",
                    Courses =
                    [
                        new CreateProgramCourseRequest
                        {
                            Name = "Collection isolation course",
                            CurrentFee = 100
                        }
                    ]
                },
                CancellationToken.None);
            _additionalProgramIds.Add(program.Id);
            var course = Assert.Single(program.Courses);
            _additionalCourseIds.Add(course.Id);

            var student = await new StudentEnrollmentService(setupContext).EnrollAsync(
                new CreateStudentRequest
                {
                    BranchId = otherBranch.Id,
                    ProgramId = program.Id,
                    Name = "Other branch student",
                    Mobile = "01000000003",
                    DiscountPercent = 0,
                    CourseIds = [course.Id]
                },
                CancellationToken.None);
            otherBranchStudentId = student.Id;
        }

        var targetDayPayment = await CreatePaymentAsync(30);
        var otherDayPayment = await CreatePaymentAsync(40);
        var otherBranchPayment = await CreatePaymentForAsync(otherBranchStudentId, otherBranchId, 50);

        // Put one receipt at Dhaka midnight, one just before it on the prior day,
        // and the other branch's receipt at the same instant as the target receipt.
        await using (var updateContext = CreateDbContext())
        {
            var targetRecord = await updateContext.Payments
                .SingleAsync(payment => payment.Id == targetDayPayment.Id);
            targetRecord.ReceivedAtUtc = new DateTime(2026, 5, 9, 18, 0, 0, DateTimeKind.Utc);

            var otherDayRecord = await updateContext.Payments
                .SingleAsync(payment => payment.Id == otherDayPayment.Id);
            otherDayRecord.ReceivedAtUtc = new DateTime(2026, 5, 9, 17, 59, 59, DateTimeKind.Utc);

            var otherBranchRecord = await updateContext.Payments
                .SingleAsync(payment => payment.Id == otherBranchPayment.Id);
            otherBranchRecord.ReceivedAtUtc = targetRecord.ReceivedAtUtc;

            await updateContext.SaveChangesAsync();
        }

        await using var dbContext = CreateDbContext();
        var report = await new DailyCollectionService(dbContext).GetAsync(
            _branchId,
            new DateOnly(2026, 5, 10),
            CancellationToken.None);

        Assert.Equal(_branchId, report.BranchId);
        Assert.Equal(new DateOnly(2026, 5, 10), report.Date);
        Assert.Equal(30, report.GrossReceivedAmount);
        Assert.Equal(1, report.PaymentCount);
        Assert.Equal(targetDayPayment.Id, Assert.Single(report.Payments).PaymentId);
    }

    // Collection and reversal events belong to the branch handling each cash event, not enrollment.
    [Fact]
    public async Task PaymentsAndReversalsUseTheirCashHandlingBranches()
    {
        await using var catalogContext = CreateDbContext();
        var collectionBranch = await new CatalogService(catalogContext).CreateBranchAsync(
            new CreateBranchRequest { Name = "Cross-branch collection branch" },
            CancellationToken.None);
        _additionalBranchIds.Add(collectionBranch.Id);

        var payment = await CreatePaymentForAsync(_studentId, collectionBranch.Id, 60);
        Assert.Equal(collectionBranch.Id, payment.BranchId);
        Assert.Equal(collectionBranch.Name, payment.BranchName);
        Assert.StartsWith(collectionBranch.Code, payment.ReceiptNumber, StringComparison.Ordinal);

        var reversal = await ReverseAsync(
            payment.Id,
            "Processed at the enrollment branch",
            _branchId);
        Assert.Equal(_branchId, reversal.ReversalBranchId);
        Assert.Equal("Ledger test branch", reversal.ReversalBranchName);

        // Pin event timestamps to verify that each event is assigned to its processing branch and day.
        await using (var updateContext = CreateDbContext())
        {
            var record = await updateContext.Payments.SingleAsync(value => value.Id == payment.Id);
            record.ReceivedAtUtc = new DateTime(2026, 4, 4, 17, 59, 0, DateTimeKind.Utc);
            record.ReversedAtUtc = new DateTime(2026, 4, 4, 18, 0, 0, DateTimeKind.Utc);
            await updateContext.SaveChangesAsync();
        }

        await using var reportContext = CreateDbContext();
        var reportService = new DailyCollectionService(reportContext);
        var receiptReport = await reportService.GetAsync(
            collectionBranch.Id,
            new DateOnly(2026, 4, 4),
            CancellationToken.None);
        Assert.Equal(60, receiptReport.GrossReceivedAmount);
        Assert.Equal(0, receiptReport.ReversedAmount);
        Assert.Equal(payment.Id, Assert.Single(receiptReport.Payments).PaymentId);
        Assert.Empty(receiptReport.ReversalEvents);

        var reversalReport = await reportService.GetAsync(
            _branchId,
            new DateOnly(2026, 4, 5),
            CancellationToken.None);
        Assert.Equal(0, reversalReport.GrossReceivedAmount);
        Assert.Equal(60, reversalReport.ReversedAmount);
        Assert.Equal(-60, reversalReport.NetCollectionAmount);
        Assert.Equal(payment.Id, Assert.Single(reversalReport.ReversalEvents).PaymentId);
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
                    _branchId,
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
                _branchId,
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

    // Measures 200 committed payments with bounded concurrency using the disposable PostgreSQL database.
    [Fact]
    public async Task ProcessesTwoHundredPaymentsWithinOneMinute()
    {
        List<Student> students;
        await using (var seedContext = CreateDbContext())
        {
            students = Enumerable.Range(1, LoadTestPaymentCount)
                .Select(index => new Student
                {
                    BranchId = _branchId,
                    ProgramId = _programId,
                    Name = $"Load test student {index:D3}",
                    Mobile = $"019{index:D8}",
                    DiscountPercent = 0,
                    TotalFeeAtEnrollment = 200,
                    DiscountAmount = 0,
                    PayableAmount = 200,
                    Courses =
                    [
                        new StudentCourse
                        {
                            ProgramId = _programId,
                            CourseId = _courseId,
                            FeeAtEnrollment = 200
                        }
                    ]
                })
                .ToList();

            seedContext.Students.AddRange(students);
            await seedContext.SaveChangesAsync();
        }

        var studentIds = students.Select(student => student.Id).ToArray();
        var stopwatch = Stopwatch.StartNew();
        using var concurrencyLimiter = new SemaphoreSlim(LoadTestMaximumConcurrency);
        var payments = await Task.WhenAll(
            students.Select(async student =>
            {
                await concurrencyLimiter.WaitAsync();
                try
                {
                    return await CreatePaymentForAsync(student.Id, 1);
                }
                finally
                {
                    concurrencyLimiter.Release();
                }
            }));
        stopwatch.Stop();

        _output.WriteLine(
            $"PostgreSQL-backed service test: {payments.Length} payments with concurrency capped at " +
            $"{LoadTestMaximumConcurrency} completed in {stopwatch.Elapsed.TotalSeconds:F2} seconds. " +
            $"Extrapolated short-batch rate: " +
            $"{payments.Length / stopwatch.Elapsed.TotalMinutes:F0} payments/minute " +
            "(not sustained HTTP/API throughput).");

        Assert.True(
            stopwatch.Elapsed <= LoadTestMaximumDuration,
            $"Processing {LoadTestPaymentCount} payments took {stopwatch.Elapsed.TotalSeconds:F2} seconds; " +
            $"the maximum is {LoadTestMaximumDuration.TotalSeconds:F0} seconds.");
        Assert.Equal(LoadTestPaymentCount, payments.Length);
        Assert.Equal(LoadTestPaymentCount, payments.Select(payment => payment.Id).Distinct().Count());
        Assert.Equal(LoadTestPaymentCount, payments.Select(payment => payment.ReceiptNumber).Distinct().Count());
        Assert.All(payments, payment => Assert.Equal(_branchId, payment.BranchId));

        await using var verifyContext = CreateDbContext();
        var persistedPayments = verifyContext.Payments
            .AsNoTracking()
            .Where(payment => studentIds.Contains(payment.StudentId));
        Assert.Equal(LoadTestPaymentCount, await persistedPayments.CountAsync());
        Assert.Equal(LoadTestPaymentCount, await persistedPayments.SumAsync(payment => payment.Amount));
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

    private Task<PaymentResponse> CreatePaymentForAsync(Guid studentId, int amount)
    {
        return CreatePaymentForAsync(studentId, _branchId, amount);
    }

    private async Task<PaymentResponse> CreatePaymentForAsync(
        Guid studentId,
        Guid collectionBranchId,
        int amount)
    {
        // Isolate each operation in a fresh context, just like separate requests.
        await using var dbContext = CreateDbContext();
        return await new PaymentService(dbContext).CreateAsync(
            studentId,
            collectionBranchId,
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

    private async Task<PaymentResponse> ReverseAsync(
        Guid paymentId,
        string reason,
        Guid? reversalBranchId = null)
    {
        // Use a separate context so reversal state is read from PostgreSQL.
        await using var dbContext = CreateDbContext();
        return await new PaymentService(dbContext).ReverseAsync(
            paymentId,
            reversalBranchId ?? _branchId,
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
                _branchId,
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
                _branchId,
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
