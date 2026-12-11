using backend.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace backend.tests;

// Verifies the demo fixture against PostgreSQL without touching any non-test database.
public sealed class DemoDataSeederTests : IAsyncLifetime
{
    private const string RequiredTestDatabase = "student_fee_ledger_tests";
    private const string DemoBranchName = "Demo Branch";
    private readonly DbContextOptions<FeeLedgerDbContext> _dbOptions;

    public DemoDataSeederTests()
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
    }

    public async Task InitializeAsync()
    {
        await using var dbContext = CreateDbContext();
        await LedgerTestDatabase.EnsureMigratedAsync(dbContext);
        await RemoveDemoDataAsync(dbContext);
    }

    public async Task DisposeAsync()
    {
        await using var dbContext = CreateDbContext();
        await RemoveDemoDataAsync(dbContext);
    }

    [Fact]
    public async Task SeedIsRepeatableAndCreatesAValidLedgerScenario()
    {
        await using (var dbContext = CreateDbContext())
        {
            Assert.True(await new DemoDataSeeder(dbContext).SeedAsync());
        }

        await using (var dbContext = CreateDbContext())
        {
            Assert.False(await new DemoDataSeeder(dbContext).SeedAsync());

            var branch = await dbContext.Branches
                .SingleAsync(value => value.Name == DemoBranchName);
            Assert.Matches("^[0-9]{2}$", branch.Code);
            Assert.Equal(4, branch.NextReceiptSequence);

            var students = await dbContext.Students
                .Where(student => student.BranchId == branch.Id)
                .Include(student => student.Courses)
                .Include(student => student.Payments)
                .OrderBy(student => student.Name)
                .ToListAsync();
            Assert.Equal(2, students.Count);
            Assert.Equal(2, students[0].Courses.Count);
            Assert.Equal(18_000, students[0].PayableAmount);
            Assert.Equal(13_000, students[0].PayableAmount -
                students[0].Payments.Where(payment => payment.ReversedAtUtc is null)
                    .Sum(payment => payment.Amount));

            var payments = students.SelectMany(student => student.Payments).ToList();
            Assert.Equal(3, payments.Count);
            Assert.Equal(1, payments.Count(payment => payment.ReversedAtUtc is not null));
            Assert.Equal(3, payments.Select(payment => payment.ReceiptNumber).Distinct().Count());
            Assert.All(payments, payment => Assert.StartsWith(branch.Code, payment.ReceiptNumber));
        }
    }

    private FeeLedgerDbContext CreateDbContext() => new(_dbOptions);

    private static async Task RemoveDemoDataAsync(FeeLedgerDbContext dbContext)
    {
        var branch = await dbContext.Branches
            .SingleOrDefaultAsync(value => value.Name == DemoBranchName);
        if (branch is null)
        {
            return;
        }

        var students = await dbContext.Students
            .Where(student => student.BranchId == branch.Id)
            .ToListAsync();
        var studentIds = students.Select(student => student.Id).ToArray();
        var payments = await dbContext.Payments
            .Where(payment => studentIds.Contains(payment.StudentId))
            .ToListAsync();
        var programIds = await dbContext.Programs
            .Where(program => program.BranchId == branch.Id)
            .Select(program => program.Id)
            .ToArrayAsync();
        var courses = await dbContext.Courses
            .Where(course => programIds.Contains(course.TrainingProgramId))
            .ToListAsync();
        var studentCourses = await dbContext.StudentCourses
            .Where(studentCourse => studentIds.Contains(studentCourse.StudentId))
            .ToListAsync();
        var programs = await dbContext.Programs
            .Where(program => programIds.Contains(program.Id))
            .ToListAsync();

        dbContext.Payments.RemoveRange(payments);
        dbContext.StudentCourses.RemoveRange(studentCourses);
        dbContext.Students.RemoveRange(students);
        dbContext.Courses.RemoveRange(courses);
        dbContext.Programs.RemoveRange(programs);
        dbContext.Branches.Remove(branch);
        await dbContext.SaveChangesAsync();
    }
}
