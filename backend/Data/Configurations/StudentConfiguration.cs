using backend.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace backend.Data.Configurations;

// Enforces that the selected program belongs to the student's branch.
public class StudentConfiguration : IEntityTypeConfiguration<Student>
{
    // Applies enrollment snapshots and branch/program integrity constraints.
    public void Configure(EntityTypeBuilder<Student> builder)
    {
        // Keep percentage bounds and the saved fee arithmetic valid even for direct database writes.
        builder.ToTable("Students", table =>
        {
            table.HasCheckConstraint(
                "CK_Students_DiscountPercent_Range",
                "\"DiscountPercent\" BETWEEN 0 AND 100");
            table.HasCheckConstraint(
                "CK_Students_FeeAmounts_NonNegative",
                "\"TotalFeeAtEnrollment\" >= 0 AND \"DiscountAmount\" BETWEEN 0 AND \"TotalFeeAtEnrollment\" " +
                "AND \"PayableAmount\" = \"TotalFeeAtEnrollment\" - \"DiscountAmount\"");
        });

        // These alternate keys are targets for the student-course and payment composite foreign keys.
        builder.HasKey(student => student.Id);
        builder.HasAlternateKey(student => new { student.Id, student.ProgramId });
        builder.HasAlternateKey(student => new { student.BranchId, student.Id });
        builder.Property(student => student.Name).HasMaxLength(160).IsRequired();
        builder.Property(student => student.Mobile).HasMaxLength(32).IsRequired();
        builder.Property(student => student.DiscountPercent).HasPrecision(5, 2);

        // Support student lookup by the mobile number shown in the UI.
        builder.HasIndex(student => student.Mobile);

        // Enrollment is tied to one branch and only to a program owned by that branch.
        builder
            .HasOne(student => student.Branch)
            .WithMany(branch => branch.Students)
            .HasForeignKey(student => student.BranchId)
            .OnDelete(DeleteBehavior.Restrict);

        builder
            .HasOne(student => student.Program)
            .WithMany(program => program.Students)
            .HasForeignKey(student => new { student.BranchId, student.ProgramId })
            .HasPrincipalKey(program => new { program.BranchId, program.Id })
            .OnDelete(DeleteBehavior.Restrict);
    }
}
