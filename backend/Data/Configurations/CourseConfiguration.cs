using backend.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace backend.Data.Configurations;

// Stores current course fees while preventing referenced courses from deletion.
public class CourseConfiguration : IEntityTypeConfiguration<Course>
{
    // Applies course fee, naming, and program relationship constraints.
    public void Configure(EntityTypeBuilder<Course> builder)
    {
        // Current fees must be positive; the composite key supports same-program enrollment checks.
        builder.ToTable("Courses", table =>
            table.HasCheckConstraint("CK_Courses_CurrentFee_Positive", "\"CurrentFee\" > 0"));

        builder.HasKey(course => course.Id);
        builder.HasAlternateKey(course => new { course.TrainingProgramId, course.Id });
        builder.Property(course => course.Name).HasMaxLength(160).IsRequired();

        // Do not allow duplicate course names within one program.
        builder.HasIndex(course => new { course.TrainingProgramId, course.Name }).IsUnique();

        // Prevent deleting a course after students have referenced its fee snapshot.
        builder
            .HasOne(course => course.Program)
            .WithMany(program => program.Courses)
            .HasForeignKey(course => course.TrainingProgramId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
