using backend.Application.Errors;
using backend.Contracts.Branches;
using backend.Contracts.Courses;
using backend.Contracts.Programs;
using backend.Data;
using backend.Models;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace backend.Application.Services;

/// <summary>Applies catalog rules and maps branch, program, and course data to API contracts.</summary>
public sealed class CatalogService(FeeLedgerDbContext dbContext) : ICatalogService
{
    public async Task<BranchResponse> CreateBranchAsync(
        CreateBranchRequest request,
        CancellationToken cancellationToken)
    {
        var name = NormalizeName(request.Name, 120, "Branch name");

        // Serialize branch creation so two cashiers cannot receive the same two-digit prefix.
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        await dbContext.Database.ExecuteSqlRawAsync(
            "LOCK TABLE \"Branches\" IN EXCLUSIVE MODE",
            cancellationToken);

        // Branches are never deleted through the API, so advancing from the highest code prevents reuse.
        var highestCode = await dbContext.Branches
            .OrderByDescending(branch => branch.Code)
            .Select(branch => branch.Code)
            .FirstOrDefaultAsync(cancellationToken);
        var nextCode = highestCode is null
            ? 1
            : int.Parse(highestCode, System.Globalization.CultureInfo.InvariantCulture) + 1;

        if (nextCode > 99)
        {
            throw new LedgerException(
                LedgerErrorCode.Conflict,
                "The system supports no more than 99 branches.");
        }

        var branch = new Branch
        {
            Name = name,
            Code = nextCode.ToString("D2", System.Globalization.CultureInfo.InvariantCulture)
        };

        dbContext.Branches.Add(branch);
        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return ToResponse(branch);
    }

    public async Task<IReadOnlyList<BranchResponse>> GetBranchesAsync(
        CancellationToken cancellationToken)
    {
        // Stable ordering makes the branch selector predictable for API consumers.
        var branches = await dbContext.Branches
            .AsNoTracking()
            .OrderBy(branch => branch.Code)
            .ToListAsync(cancellationToken);

        return branches.Select(ToResponse).ToList();
    }

    public async Task<BranchResponse?> GetBranchAsync(
        Guid branchId,
        CancellationToken cancellationToken)
    {
        var branch = await dbContext.Branches
            .AsNoTracking()
            .SingleOrDefaultAsync(value => value.Id == branchId, cancellationToken);

        return branch is null ? null : ToResponse(branch);
    }

    public async Task<ProgramResponse> CreateProgramAsync(
        CreateProgramRequest request,
        CancellationToken cancellationToken)
    {
        if (request.BranchId == Guid.Empty)
        {
            throw new LedgerException(LedgerErrorCode.InvalidRequest, "A branch must be selected.");
        }

        var name = NormalizeName(request.Name, 160, "Program name");
        if (request.Courses is null || request.Courses.Count == 0)
        {
            throw new LedgerException(
                LedgerErrorCode.InvalidRequest,
                "At least one course is required when creating a program.");
        }

        if (request.Courses.Any(course => course is null))
        {
            throw new LedgerException(
                LedgerErrorCode.InvalidRequest,
                "Course entries cannot be null.");
        }

        var courses = request.Courses
            .Select(course => new
            {
                Name = NormalizeName(course.Name, 160, "Course name"),
                course.CurrentFee
            })
            .ToList();

        if (courses.Any(course => course.CurrentFee <= 0))
        {
            throw new LedgerException(
                LedgerErrorCode.InvalidRequest,
                "Every course fee must be a positive whole-taka amount.");
        }

        if (courses.Select(course => course.Name).Distinct(StringComparer.Ordinal).Count() != courses.Count)
        {
            throw new LedgerException(
                LedgerErrorCode.InvalidRequest,
                "Course names in a program must be unique.");
        }

        // Verify ownership before creating the program so branch IDs cannot be guessed or mismatched.
        var branch = await dbContext.Branches
            .SingleOrDefaultAsync(value => value.Id == request.BranchId, cancellationToken);
        if (branch is null)
        {
            throw new LedgerException(LedgerErrorCode.NotFound, "Branch was not found.");
        }

        var programNameExists = await dbContext.Programs
            .AnyAsync(
                program => program.BranchId == request.BranchId && program.Name == name,
                cancellationToken);
        if (programNameExists)
        {
            throw new LedgerException(
                LedgerErrorCode.Conflict,
                "A program with this name already exists in the branch.");
        }

        var program = new TrainingProgram
        {
            BranchId = branch.Id,
            Branch = branch,
            Name = name,
            Courses = courses.Select(course => new Course
            {
                Name = course.Name,
                CurrentFee = course.CurrentFee
            }).ToList()
        };

        dbContext.Programs.Add(program);
        try
        {
            // Save the program and initial catalog together to avoid a program without its courses.
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (
            IsUniqueViolation(exception, "IX_Programs_BranchId_Name"))
        {
            // A concurrent create may pass the pre-check, so translate the database constraint too.
            throw new LedgerException(
                LedgerErrorCode.Conflict,
                "A program with this name already exists in the branch.");
        }

        return ToResponse(program, branch.Name);
    }

    public async Task<IReadOnlyList<ProgramResponse>> GetProgramsAsync(
        CancellationToken cancellationToken)
    {
        // Return current catalog prices, not student-specific historical fee snapshots.
        var programs = await dbContext.Programs
            .AsNoTracking()
            .Include(program => program.Branch)
            .Include(program => program.Courses)
            .OrderBy(program => program.Branch.Name)
            .ThenBy(program => program.Name)
            .ToListAsync(cancellationToken);

        return programs
            .Select(program => ToResponse(program, program.Branch.Name))
            .ToList();
    }

    public async Task<ProgramResponse?> GetProgramAsync(
        Guid programId,
        CancellationToken cancellationToken)
    {
        var program = await dbContext.Programs
            .AsNoTracking()
            .Include(value => value.Branch)
            .Include(value => value.Courses)
            .SingleOrDefaultAsync(value => value.Id == programId, cancellationToken);

        return program is null ? null : ToResponse(program, program.Branch.Name);
    }

    public async Task<CourseResponse> UpdateCourseFeeAsync(
        Guid courseId,
        UpdateCourseFeeRequest request,
        CancellationToken cancellationToken)
    {
        if (request.CurrentFee <= 0)
        {
            throw new LedgerException(
                LedgerErrorCode.InvalidRequest,
                "Course fee must be a positive whole-taka amount.");
        }

        var course = await dbContext.Courses
            .SingleOrDefaultAsync(value => value.Id == courseId, cancellationToken);
        if (course is null)
        {
            throw new LedgerException(LedgerErrorCode.NotFound, "Course was not found.");
        }

        // Only the catalog price changes; each student's saved fee snapshot remains untouched.
        course.CurrentFee = request.CurrentFee;
        await dbContext.SaveChangesAsync(cancellationToken);

        return ToResponse(course);
    }

    private static BranchResponse ToResponse(Branch branch)
    {
        return new BranchResponse(branch.Id, branch.Name, branch.Code);
    }

    private static ProgramResponse ToResponse(TrainingProgram program, string branchName)
    {
        return new ProgramResponse(
            program.Id,
            program.BranchId,
            branchName,
            program.Name,
            program.Courses
                .OrderBy(course => course.Name)
                .Select(ToResponse)
                .ToList());
    }

    private static CourseResponse ToResponse(Course course)
    {
        return new CourseResponse(
            course.Id,
            course.TrainingProgramId,
            course.Name,
            course.CurrentFee);
    }

    private static string NormalizeName(string? value, int maximumLength, string fieldName)
    {
        var normalized = value?.Trim();
        if (string.IsNullOrWhiteSpace(normalized) || normalized.Length > maximumLength)
        {
            throw new LedgerException(
                LedgerErrorCode.InvalidRequest,
                $"{fieldName} is required and must be at most {maximumLength} characters.");
        }

        return normalized;
    }

    private static bool IsUniqueViolation(DbUpdateException exception, string expectedConstraint)
    {
        // Map only the named catalog constraint; unrelated database failures must remain visible.
        return exception.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation,
            ConstraintName: var constraintName
        } && string.Equals(constraintName, expectedConstraint, StringComparison.Ordinal);
    }
}
