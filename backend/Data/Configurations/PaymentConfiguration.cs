using backend.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace backend.Data.Configurations;

// Preserves payment receipts and enforces consistent reversal audit data.
public class PaymentConfiguration : IEntityTypeConfiguration<Payment>
{
    // Applies receipt uniqueness, positive amounts, and reversal invariants.
    public void Configure(EntityTypeBuilder<Payment> builder)
    {
        // Enforce receipt format, positive amounts, and complete reversal audit data in PostgreSQL.
        builder.ToTable("Payments", table =>
        {
            table.HasCheckConstraint("CK_Payments_Amount_Positive", "\"Amount\" > 0");
            table.HasCheckConstraint(
                "CK_Payments_ReceiptNumber_Format",
                "\"ReceiptNumber\" ~ '^[0-9]{10}$'");
            table.HasCheckConstraint(
                "CK_Payments_Reversal_Reason",
                "(\"ReversedAtUtc\" IS NULL AND \"ReversalReason\" IS NULL AND \"ReversalBranchId\" IS NULL) OR " +
                "(\"ReversedAtUtc\" IS NOT NULL AND \"ReversalReason\" IS NOT NULL AND " +
                "length(trim(\"ReversalReason\")) > 0 AND \"ReversalBranchId\" IS NOT NULL)");
            table.HasCheckConstraint(
                "CK_Payments_Reversal_After_Receipt",
                "\"ReversedAtUtc\" IS NULL OR \"ReversedAtUtc\" >= \"ReceivedAtUtc\"");
        });

        builder.HasKey(payment => payment.Id);
        builder.Property(payment => payment.ReceiptNumber).HasMaxLength(10).IsRequired();
        builder.Property(payment => payment.ReversalReason).HasMaxLength(500);

        // Store UTC instants using PostgreSQL's timezone-aware timestamp type.
        builder.Property(payment => payment.ReceivedAtUtc).HasColumnType("timestamp with time zone");
        builder.Property(payment => payment.ReversedAtUtc).HasColumnType("timestamp with time zone");

        // Receipt uniqueness is global because each receipt embeds its unique branch code.
        builder.HasIndex(payment => payment.ReceiptNumber).IsUnique();

        builder.HasIndex(payment => new { payment.BranchId, payment.ReceivedAtUtc });
        builder.HasIndex(payment => new { payment.ReversalBranchId, payment.ReversedAtUtc });

        // A student can pay at a different branch from the one where they enrolled.
        builder
            .HasOne(payment => payment.Student)
            .WithMany(student => student.Payments)
            .HasForeignKey(payment => payment.StudentId)
            .OnDelete(DeleteBehavior.Restrict);

        builder
            .HasOne(payment => payment.Branch)
            .WithMany(branch => branch.Payments)
            .HasForeignKey(payment => payment.BranchId)
            .OnDelete(DeleteBehavior.Restrict);

        builder
            .HasOne(payment => payment.ReversalBranch)
            .WithMany()
            .HasForeignKey(payment => payment.ReversalBranchId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
