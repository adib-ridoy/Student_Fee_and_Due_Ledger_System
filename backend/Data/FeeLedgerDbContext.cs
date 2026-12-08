using backend.Models;
using Microsoft.EntityFrameworkCore;

namespace backend.Data;

// Exposes the ledger's entities and applies their dedicated database mappings.
public class FeeLedgerDbContext(DbContextOptions<FeeLedgerDbContext> options) : DbContext(options)
{
    // Expose the ledger entities and enrollment join table for EF Core queries.
    public DbSet<Branch> Branches => Set<Branch>();

    public DbSet<TrainingProgram> Programs => Set<TrainingProgram>();

    public DbSet<Course> Courses => Set<Course>();

    public DbSet<Student> Students => Set<Student>();

    public DbSet<StudentCourse> StudentCourses => Set<StudentCourse>();

    public DbSet<Payment> Payments => Set<Payment>();

    // Loads the focused entity configurations from this backend assembly.
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // Discover per-entity mappings here so database rules stay separated by entity.
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(FeeLedgerDbContext).Assembly);
        base.OnModelCreating(modelBuilder);
    }
}
