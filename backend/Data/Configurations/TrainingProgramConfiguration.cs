using backend.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace backend.Data.Configurations;

// Ensures a program belongs to one branch and is uniquely named within it.
public class TrainingProgramConfiguration : IEntityTypeConfiguration<TrainingProgram>
{
    // Applies branch ownership and per-branch program uniqueness.
    public void Configure(EntityTypeBuilder<TrainingProgram> builder)
    {
        builder.ToTable("Programs");
        builder.HasKey(program => program.Id);
        builder.HasAlternateKey(program => new { program.BranchId, program.Id });
        builder.Property(program => program.Name).HasMaxLength(160).IsRequired();
        builder.HasIndex(program => new { program.BranchId, program.Name }).IsUnique();

        builder
            .HasOne(program => program.Branch)
            .WithMany(branch => branch.Programs)
            .HasForeignKey(program => program.BranchId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
