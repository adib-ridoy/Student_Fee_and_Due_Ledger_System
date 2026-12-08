using backend.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace backend.Data.Configurations;

// Defines branch identity, branch-code uniqueness, and receipt sequence limits.
public class BranchConfiguration : IEntityTypeConfiguration<Branch>
{
    // Applies branch code and receipt-sequence database constraints.
    public void Configure(EntityTypeBuilder<Branch> builder)
    {
        // Restrict codes to 01-99 and allow 100000000 only as the exhausted-sequence sentinel.
        builder.ToTable("Branches", table =>
        {
            table.HasCheckConstraint(
                "CK_Branches_Code_Format",
                "\"Code\" ~ '^(0[1-9]|[1-9][0-9])$'");
            table.HasCheckConstraint(
                "CK_Branches_ReceiptSequence_Range",
                "\"NextReceiptSequence\" BETWEEN 1 AND 100000000");
        });

        // A unique code identifies the branch prefix embedded in every receipt.
        builder.HasKey(branch => branch.Id);
        builder.Property(branch => branch.Name).HasMaxLength(120).IsRequired();
        builder.Property(branch => branch.Code).HasMaxLength(2).IsRequired();
        builder.HasIndex(branch => branch.Code).IsUnique();
    }
}
