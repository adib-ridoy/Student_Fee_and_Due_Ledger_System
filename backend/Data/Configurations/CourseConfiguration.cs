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
        builder.ToTable("Courses", table =>
            table.HasCheckConstraint("CK_Courses_CurrentFee_Positive", "\"CurrentFee\" > 0"));

        builder.HasKey(course => course.Id);
        builder.HasAlternateKey(course => new { course.TrainingProgramId, course.Id });
        builder.Property(course => course.Name).HasMaxLength(160).IsRequired();
        builder.HasIndex(course => new { course.TrainingProgramId, course.Name }).IsUnique();

        builder
            .HasOne(course => course.Program)
            .WithMany(program => program.Courses)
            .HasForeignKey(course => course.TrainingProgramId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
