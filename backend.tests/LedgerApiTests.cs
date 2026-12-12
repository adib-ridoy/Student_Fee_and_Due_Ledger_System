using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using backend.Contracts.Branches;
using backend.Contracts.Payments;
using backend.Contracts.Programs;
using backend.Contracts.Reports;
using backend.Contracts.Students;
using backend.Data;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Npgsql;

namespace backend.tests;

// Exercises the real ASP.NET routing, model validation, controllers, and exception pipeline over HTTP.
public sealed class LedgerApiTests : IAsyncLifetime
{
    private readonly LedgerApiWebApplicationFactory _factory = new();
    private readonly List<Guid> _createdBranchIds = [];
    private HttpClient? _client;

    private HttpClient Client =>
        _client ?? throw new InvalidOperationException("The HTTP test client has not been initialized.");

    public async Task InitializeAsync()
    {
        // Minimal hosting reads environment configuration before WebApplicationFactory overrides it.
        // Set the guarded test connection only while the host boots, then restore the process setting.
        _client = _factory.CreateTestClient();

        await using var scope = _factory.Services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<FeeLedgerDbContext>();

        // Keep clean test databases usable and coordinate this with the direct-service test suite.
        await LedgerTestDatabase.EnsureMigratedAsync(dbContext);
    }

    public async Task DisposeAsync()
    {
        // Remove only this test's branch graphs and cross-branch payment records.
        if (_createdBranchIds.Count > 0)
        {
            await using var scope = _factory.Services.CreateAsyncScope();
            var dbContext = scope.ServiceProvider.GetRequiredService<FeeLedgerDbContext>();
            await RemoveBranchGraphsAsync(dbContext, _createdBranchIds);
        }

        _client?.Dispose();
        await _factory.DisposeAsync();
    }

    [Fact]
    public async Task CashierWorkflowReturnsExpectedHttpContractsAndLedgerResults()
    {
        var uniqueSuffix = Guid.NewGuid().ToString("N");

        // Branch creation must return a usable resource URL and its unique two-digit receipt prefix.
        using var branchResponse = await Client.PostAsJsonAsync(
            "/branches",
            new CreateBranchRequest { Name = $"HTTP test branch {uniqueSuffix}" });
        Assert.Equal(HttpStatusCode.Created, branchResponse.StatusCode);

        var branch = await ReadJsonAsync<BranchResponse>(branchResponse);
        _createdBranchIds.Add(branch.Id);
        var branchPath = AssertLocation(branchResponse, $"/branches/{branch.Id}");
        Assert.Matches("^[0-9]{2}$", branch.Code);

        using (var getBranchResponse = await Client.GetAsync(branchPath))
        {
            Assert.Equal(HttpStatusCode.OK, getBranchResponse.StatusCode);
            var fetchedBranch = await ReadJsonAsync<BranchResponse>(getBranchResponse);
            Assert.Equal(branch.Id, fetchedBranch.Id);
            Assert.Equal(branch.Code, fetchedBranch.Code);
        }

        // Program and course creation validates nested JSON and returns a resolvable Location.
        using var programResponse = await Client.PostAsJsonAsync(
            "/programs",
            new CreateProgramRequest
            {
                BranchId = branch.Id,
                Name = $"HTTP test program {uniqueSuffix}",
                Courses =
                [
                    new CreateProgramCourseRequest
                    {
                        Name = $"HTTP test course {uniqueSuffix}",
                        CurrentFee = 200
                    }
                ]
            });
        Assert.Equal(HttpStatusCode.Created, programResponse.StatusCode);

        var program = await ReadJsonAsync<ProgramResponse>(programResponse);
        var programPath = AssertLocation(programResponse, $"/programs/{program.Id}");
        var course = Assert.Single(program.Courses);
        Assert.Equal(branch.Id, program.BranchId);
        Assert.Equal(200, course.CurrentFee);

        using (var getProgramResponse = await Client.GetAsync(programPath))
        {
            Assert.Equal(HttpStatusCode.OK, getProgramResponse.StatusCode);
            var fetchedProgram = await ReadJsonAsync<ProgramResponse>(getProgramResponse);
            Assert.Equal(program.Id, fetchedProgram.Id);
            Assert.Equal(course.Id, Assert.Single(fetchedProgram.Courses).Id);
        }

        var studentRequest = new CreateStudentRequest
        {
            BranchId = branch.Id,
            ProgramId = program.Id,
            Name = $"HTTP Test Student {uniqueSuffix}",
            Mobile = $"01{Random.Shared.Next(0, 1_000_000_000):D9}",
            DiscountPercent = 25,
            CourseIds = [course.Id]
        };

        // Data-annotation failures must be returned by the HTTP validation pipeline as Problem Details.
        using (var invalidStudentResponse = await Client.PostAsJsonAsync(
                   "/students",
                   studentRequest with { DiscountPercent = 101 }))
        {
            await AssertProblemResponseAsync(invalidStudentResponse, HttpStatusCode.BadRequest, hasFieldErrors: true);
        }

        // A valid enrollment snapshots its fee and gives the caller a GET URL for the new ledger.
        using var studentResponse = await Client.PostAsJsonAsync("/students", studentRequest);
        Assert.Equal(HttpStatusCode.Created, studentResponse.StatusCode);

        var student = await ReadJsonAsync<StudentLedgerResponse>(studentResponse);
        var studentPath = AssertLocation(studentResponse, $"/students/{student.Id}");
        Assert.Equal(200, student.TotalFeeAtEnrollment);
        Assert.Equal(50, student.DiscountAmount);
        Assert.Equal(150, student.PayableAmount);
        Assert.Equal(150, student.DueAmount);
        Assert.Equal(200, Assert.Single(student.Courses).FeeAtEnrollment);

        // The register can find an enrollment without restricting the selected cashier branch.
        using (var studentSearchResponse = await Client.GetAsync(
                   $"/students?page=1&pageSize=50&search={Uri.EscapeDataString(student.Name)}"))
        {
            Assert.Equal(HttpStatusCode.OK, studentSearchResponse.StatusCode);
            var studentPage = await ReadJsonAsync<StudentListPageResponse>(studentSearchResponse);
            var listedStudent = Assert.Single(studentPage.Items, item => item.Id == student.Id);
            Assert.Equal(branch.Id, listedStudent.BranchId);
        }

        using var cashierBranchResponse = await Client.PostAsJsonAsync(
            "/branches",
            new CreateBranchRequest { Name = $"HTTP cashier branch {uniqueSuffix}" });
        Assert.Equal(HttpStatusCode.Created, cashierBranchResponse.StatusCode);
        var cashierBranch = await ReadJsonAsync<BranchResponse>(cashierBranchResponse);
        _createdBranchIds.Add(cashierBranch.Id);

        using (var getStudentResponse = await Client.GetAsync(studentPath))
        {
            Assert.Equal(HttpStatusCode.OK, getStudentResponse.StatusCode);
            var fetchedStudent = await ReadJsonAsync<StudentLedgerResponse>(getStudentResponse);
            Assert.Equal(student.Id, fetchedStudent.Id);
            Assert.Equal(student.DueAmount, fetchedStudent.DueAmount);
        }

        // The API rejects a correctly formed request that exceeds the due with HTTP 422.
        using var paymentResponse = await Client.PostAsJsonAsync(
            $"/students/{student.Id}/payments",
            new CreatePaymentRequest { BranchId = cashierBranch.Id, Amount = 80 });
        Assert.Equal(HttpStatusCode.Created, paymentResponse.StatusCode);

        var payment = await ReadJsonAsync<PaymentResponse>(paymentResponse);
        var paymentPath = AssertLocation(paymentResponse, $"/payments/{payment.Id}");
        Assert.Equal(student.Id, payment.StudentId);
        Assert.Equal(cashierBranch.Id, payment.BranchId);
        Assert.Equal(cashierBranch.Name, payment.BranchName);
        Assert.Equal(80, payment.Amount);
        Assert.Matches($"^{cashierBranch.Code}[0-9]{{8}}$", payment.ReceiptNumber);

        using (var getPaymentResponse = await Client.GetAsync(paymentPath))
        {
            Assert.Equal(HttpStatusCode.OK, getPaymentResponse.StatusCode);
            var fetchedPayment = await ReadJsonAsync<PaymentResponse>(getPaymentResponse);
            Assert.Equal(payment.Id, fetchedPayment.Id);
            Assert.Equal(payment.ReceiptNumber, fetchedPayment.ReceiptNumber);
        }

        using (var overpaymentResponse = await Client.PostAsJsonAsync(
                   $"/students/{student.Id}/payments",
                   new CreatePaymentRequest { BranchId = cashierBranch.Id, Amount = 71 }))
        {
            await AssertProblemResponseAsync(overpaymentResponse, HttpStatusCode.UnprocessableEntity);
        }

        // Verify the rejected request did not mutate the student's paid amount or due.
        using (var paidLedgerResponse = await Client.GetAsync(studentPath))
        {
            Assert.Equal(HttpStatusCode.OK, paidLedgerResponse.StatusCode);
            var paidLedger = await ReadJsonAsync<StudentLedgerResponse>(paidLedgerResponse);
            Assert.Equal(80, paidLedger.PaidAmount);
            Assert.Equal(70, paidLedger.DueAmount);
        }

        const string reversalReason = "HTTP integration test reversal.";
        using var reversalResponse = await Client.PostAsJsonAsync(
            $"{paymentPath}/reversal",
            new ReversePaymentRequest { BranchId = branch.Id, Reason = reversalReason });
        Assert.Equal(HttpStatusCode.OK, reversalResponse.StatusCode);

        var reversedPayment = await ReadJsonAsync<PaymentResponse>(reversalResponse);
        Assert.NotNull(reversedPayment.ReversedAtUtc);
        Assert.Equal(branch.Id, reversedPayment.ReversalBranchId);
        Assert.Equal(branch.Name, reversedPayment.ReversalBranchName);
        Assert.Equal(reversalReason, reversedPayment.ReversalReason);

        // The second reversal must surface as a conflict Problem Details response.
        using (var repeatedReversalResponse = await Client.PostAsJsonAsync(
                   $"{paymentPath}/reversal",
                   new ReversePaymentRequest { BranchId = branch.Id, Reason = reversalReason }))
        {
            await AssertProblemResponseAsync(repeatedReversalResponse, HttpStatusCode.Conflict);
        }

        // Reversal removes the payment from active paid totals and restores the original due.
        using (var reversedLedgerResponse = await Client.GetAsync(studentPath))
        {
            Assert.Equal(HttpStatusCode.OK, reversedLedgerResponse.StatusCode);
            var reversedLedger = await ReadJsonAsync<StudentLedgerResponse>(reversedLedgerResponse);
            Assert.Equal(0, reversedLedger.PaidAmount);
            Assert.Equal(150, reversedLedger.DueAmount);
            Assert.NotNull(Assert.Single(reversedLedger.Payments).ReversedAtUtc);
        }

        // Derive report dates from the API timestamps so this check is stable across midnight.
        var dhakaTimeZone = TimeZoneInfo.FindSystemTimeZoneById("Asia/Dhaka");
        var receiptDate = DateOnly.FromDateTime(
            TimeZoneInfo.ConvertTime(payment.ReceivedAtUtc, dhakaTimeZone).DateTime);
        var reversalDate = DateOnly.FromDateTime(
            TimeZoneInfo.ConvertTime(reversedPayment.ReversedAtUtc!.Value, dhakaTimeZone).DateTime);

        var receiptReport = await ReadCollectionReportAsync(cashierBranch.Id, receiptDate);
        Assert.Equal(cashierBranch.Id, receiptReport.BranchId);
        Assert.Equal("Asia/Dhaka", receiptReport.TimeZone);
        Assert.Equal(80, receiptReport.GrossReceivedAmount);
        Assert.Equal(0, receiptReport.ReversedAmount);
        Assert.Equal(80, receiptReport.NetCollectionAmount);
        Assert.Equal(payment.Id, Assert.Single(receiptReport.Payments).PaymentId);
        Assert.Empty(receiptReport.ReversalEvents);

        // Reversal is attributed to the enrollment branch selected to process it.
        var reversalReport = await ReadCollectionReportAsync(branch.Id, reversalDate);
        Assert.Equal(0, reversalReport.GrossReceivedAmount);
        Assert.Equal(80, reversalReport.ReversedAmount);
        Assert.Equal(-80, reversalReport.NetCollectionAmount);
        Assert.Equal(payment.Id, Assert.Single(reversalReport.ReversalEvents).PaymentId);

        // The report endpoint rejects culture-specific dates instead of guessing their meaning.
        using var invalidDateResponse = await Client.GetAsync(
            $"/branches/{branch.Id}/collections?date=09-12-2026");
        await AssertProblemResponseAsync(invalidDateResponse, HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task BranchDueReportGroupsActiveOutstandingBalancesByEnrollmentProgram()
    {
        var uniqueSuffix = Guid.NewGuid().ToString("N");
        var enrollmentBranch = await CreateBranchAsync($"Enrollment report branch {uniqueSuffix}");
        var cashierBranch = await CreateBranchAsync($"Cashier report branch {uniqueSuffix}");
        var alphaProgram = await CreateProgramAsync("Alpha", 200);
        var betaProgram = await CreateProgramAsync("Beta", 100);
        var alphaStudentWithBalance = await EnrollStudentAsync(alphaProgram, "Alpha balance");
        var fullyPaidAlphaStudent = await EnrollStudentAsync(alphaProgram, "Alpha paid");
        var betaStudent = await EnrollStudentAsync(betaProgram, "Beta balance");

        // Payments collected elsewhere still reduce due at the student's enrollment branch.
        await CreatePaymentAsync(alphaStudentWithBalance.Id, cashierBranch.Id, 75);
        await CreatePaymentAsync(fullyPaidAlphaStudent.Id, cashierBranch.Id, 200);
        var reversedPayment = await CreatePaymentAsync(betaStudent.Id, cashierBranch.Id, 40);
        await ReversePaymentAsync(reversedPayment.Id, enrollmentBranch.Id);
        await CreatePaymentAsync(betaStudent.Id, cashierBranch.Id, 60);

        using var reportResponse = await Client.GetAsync(
            $"/branches/{enrollmentBranch.Id}/due-report");
        Assert.Equal(HttpStatusCode.OK, reportResponse.StatusCode);

        var report = await ReadJsonAsync<BranchDueReportResponse>(reportResponse);
        Assert.Equal(enrollmentBranch.Id, report.BranchId);
        Assert.Equal(enrollmentBranch.Name, report.BranchName);
        Assert.Equal(3, report.StudentCount);
        Assert.Equal(165, report.TotalDue);

        var alphaSummary = Assert.Single(
            report.Programs,
            program => program.ProgramId == alphaProgram.Id);
        Assert.Equal(2, alphaSummary.StudentCount);
        Assert.Equal(125, alphaSummary.TotalDue);

        var betaSummary = Assert.Single(
            report.Programs,
            program => program.ProgramId == betaProgram.Id);
        Assert.Equal(1, betaSummary.StudentCount);
        Assert.Equal(40, betaSummary.TotalDue);
        Assert.Equal(
            new[] { $"Alpha {uniqueSuffix}", $"Beta {uniqueSuffix}" },
            report.Programs.Select(program => program.ProgramName));

        // Collection activity at a branch with no enrollments does not create branch due.
        using var cashierReportResponse = await Client.GetAsync(
            $"/branches/{cashierBranch.Id}/due-report");
        Assert.Equal(HttpStatusCode.OK, cashierReportResponse.StatusCode);
        var cashierReport = await ReadJsonAsync<BranchDueReportResponse>(cashierReportResponse);
        Assert.Equal(0, cashierReport.StudentCount);
        Assert.Equal(0, cashierReport.TotalDue);
        Assert.Empty(cashierReport.Programs);

        using var missingBranchResponse = await Client.GetAsync(
            $"/branches/{Guid.NewGuid()}/due-report");
        await AssertProblemResponseAsync(missingBranchResponse, HttpStatusCode.NotFound);

        async Task<BranchResponse> CreateBranchAsync(string name)
        {
            using var response = await Client.PostAsJsonAsync(
                "/branches",
                new CreateBranchRequest { Name = name });
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            var branch = await ReadJsonAsync<BranchResponse>(response);
            _createdBranchIds.Add(branch.Id);
            return branch;
        }

        async Task<ProgramResponse> CreateProgramAsync(string name, int fee)
        {
            using var response = await Client.PostAsJsonAsync(
                "/programs",
                new CreateProgramRequest
                {
                    BranchId = enrollmentBranch.Id,
                    Name = $"{name} {uniqueSuffix}",
                    Courses =
                    [
                        new CreateProgramCourseRequest
                        {
                            Name = $"{name} course {uniqueSuffix}",
                            CurrentFee = fee
                        }
                    ]
                });
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            return await ReadJsonAsync<ProgramResponse>(response);
        }

        async Task<StudentLedgerResponse> EnrollStudentAsync(
            ProgramResponse program,
            string name)
        {
            var course = Assert.Single(program.Courses);
            using var response = await Client.PostAsJsonAsync(
                "/students",
                new CreateStudentRequest
                {
                    BranchId = enrollmentBranch.Id,
                    ProgramId = program.Id,
                    Name = $"{name} {uniqueSuffix}",
                    Mobile = $"01{Random.Shared.Next(0, 1_000_000_000):D9}",
                    DiscountPercent = 0,
                    CourseIds = [course.Id]
                });
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            return await ReadJsonAsync<StudentLedgerResponse>(response);
        }

        async Task<PaymentResponse> CreatePaymentAsync(Guid studentId, Guid branchId, int amount)
        {
            using var response = await Client.PostAsJsonAsync(
                $"/students/{studentId}/payments",
                new CreatePaymentRequest { BranchId = branchId, Amount = amount });
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            return await ReadJsonAsync<PaymentResponse>(response);
        }

        async Task ReversePaymentAsync(Guid paymentId, Guid branchId)
        {
            using var response = await Client.PostAsJsonAsync(
                $"/payments/{paymentId}/reversal",
                new ReversePaymentRequest
                {
                    BranchId = branchId,
                    Reason = "Testing current due after reversal."
                });
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }
    }

    private async Task<DailyCollectionResponse> ReadCollectionReportAsync(Guid branchId, DateOnly date)
    {
        var dateText = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        using var response = await Client.GetAsync($"/branches/{branchId}/collections?date={dateText}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await ReadJsonAsync<DailyCollectionResponse>(response);
    }

    private static async Task<TResponse> ReadJsonAsync<TResponse>(HttpResponseMessage response)
    {
        return await response.Content.ReadFromJsonAsync<TResponse>()
            ?? throw new InvalidOperationException("The API returned an empty JSON response.");
    }

    private static string AssertLocation(HttpResponseMessage response, string expectedPath)
    {
        var location = Assert.IsType<Uri>(response.Headers.Location);
        var actualPath = location.IsAbsoluteUri ? location.AbsolutePath : location.OriginalString;
        Assert.Equal(expectedPath, actualPath);
        return actualPath;
    }

    private static async Task AssertProblemResponseAsync(
        HttpResponseMessage response,
        HttpStatusCode expectedStatus,
        bool hasFieldErrors = false)
    {
        Assert.Equal(expectedStatus, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);

        using var document = await System.Text.Json.JsonDocument.ParseAsync(
            await response.Content.ReadAsStreamAsync());
        var problem = document.RootElement;
        Assert.Equal((int)expectedStatus, problem.GetProperty("status").GetInt32());
        Assert.False(string.IsNullOrWhiteSpace(problem.GetProperty("title").GetString()));

        if (hasFieldErrors)
        {
            // Model-validation failures expose field-specific messages in the standard errors object.
            Assert.True(problem.TryGetProperty("errors", out var errors));
            Assert.Equal(System.Text.Json.JsonValueKind.Object, errors.ValueKind);
            Assert.NotEmpty(errors.EnumerateObject());
        }
        else
        {
            Assert.False(string.IsNullOrWhiteSpace(problem.GetProperty("detail").GetString()));
        }
    }

    internal static async Task RemoveBranchGraphsAsync(
        FeeLedgerDbContext dbContext,
        IReadOnlyCollection<Guid> branchIds)
    {
        var students = await dbContext.Students
            .Where(student => branchIds.Contains(student.BranchId))
            .ToListAsync();
        var studentIds = students.Select(student => student.Id).ToArray();
        var programs = await dbContext.Programs
            .Where(program => branchIds.Contains(program.BranchId))
            .ToListAsync();
        var programIds = programs.Select(program => program.Id).ToArray();

        // Delete dependents first to respect the restrictive foreign keys used by the ledger schema.
        var payments = await dbContext.Payments
            .Where(payment =>
                branchIds.Contains(payment.BranchId) ||
                (payment.ReversalBranchId.HasValue && branchIds.Contains(payment.ReversalBranchId.Value)) ||
                studentIds.Contains(payment.StudentId))
            .ToListAsync();
        var studentCourses = await dbContext.StudentCourses
            .Where(course => studentIds.Contains(course.StudentId))
            .ToListAsync();
        var courses = await dbContext.Courses
            .Where(course => programIds.Contains(course.TrainingProgramId))
            .ToListAsync();
        var branches = await dbContext.Branches
            .Where(value => branchIds.Contains(value.Id))
            .ToListAsync();

        dbContext.RemoveRange(payments);
        dbContext.RemoveRange(studentCourses);
        dbContext.RemoveRange(students);
        dbContext.RemoveRange(courses);
        dbContext.RemoveRange(programs);
        dbContext.Branches.RemoveRange(branches);

        await dbContext.SaveChangesAsync();
    }
}

// Boots the production API pipeline while refusing every database except the dedicated test database.
internal sealed class LedgerApiWebApplicationFactory : WebApplicationFactory<Program>
{
    private const string RequiredTestDatabase = "student_fee_ledger_tests";
    private const string DefaultConnectionEnvironmentKey = "ConnectionStrings__DefaultConnection";
    private const string RedisConnectionEnvironmentKey = "ConnectionStrings__Redis";
    private const string RedisPrefixEnvironmentKey = "Redis__KeyPrefix";
    private static readonly object EnvironmentConfigurationLock = new();
    private readonly string _testConnectionString;
    private readonly string? _redisConnection;
    private readonly string? _redisKeyPrefix;

    public LedgerApiWebApplicationFactory(string? redisConnection = null, string? redisKeyPrefix = null)
    {
        _redisConnection = redisConnection;
        _redisKeyPrefix = redisKeyPrefix;
        _testConnectionString = Environment.GetEnvironmentVariable("FEE_LEDGER_TEST_CONNECTION_STRING")
            ?? throw new InvalidOperationException(
                "Set FEE_LEDGER_TEST_CONNECTION_STRING to the dedicated test database.");

        var connection = new NpgsqlConnectionStringBuilder(_testConnectionString);
        if (!string.Equals(connection.Database, RequiredTestDatabase, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"HTTP integration tests require the dedicated '{RequiredTestDatabase}' database.");
        }
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        // Development avoids HTTPS redirects in TestServer; only the database connection is overridden.
        builder.UseEnvironment(Environments.Development);
        builder.ConfigureAppConfiguration((_, configuration) =>
        {
            configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] = _testConnectionString,
                ["ConnectionStrings:Redis"] = _redisConnection,
                ["Redis:KeyPrefix"] = _redisKeyPrefix
            });
        });
    }

    public HttpClient CreateTestClient()
    {
        lock (EnvironmentConfigurationLock)
        {
            var previousConnectionString =
                Environment.GetEnvironmentVariable(DefaultConnectionEnvironmentKey);
            var previousRedisConnection = Environment.GetEnvironmentVariable(RedisConnectionEnvironmentKey);
            var previousRedisPrefix = Environment.GetEnvironmentVariable(RedisPrefixEnvironmentKey);
            try
            {
                // Program reads this key while creating WebApplicationBuilder, before later overrides.
                Environment.SetEnvironmentVariable(
                    DefaultConnectionEnvironmentKey,
                    _testConnectionString);
                Environment.SetEnvironmentVariable(RedisConnectionEnvironmentKey, _redisConnection);
                Environment.SetEnvironmentVariable(RedisPrefixEnvironmentKey, _redisKeyPrefix);
                return CreateClient();
            }
            finally
            {
                // Do not leak or replace the caller's environment configuration after host startup.
                Environment.SetEnvironmentVariable(
                    DefaultConnectionEnvironmentKey,
                    previousConnectionString);
                Environment.SetEnvironmentVariable(RedisConnectionEnvironmentKey, previousRedisConnection);
                Environment.SetEnvironmentVariable(RedisPrefixEnvironmentKey, previousRedisPrefix);
            }
        }
    }
}
