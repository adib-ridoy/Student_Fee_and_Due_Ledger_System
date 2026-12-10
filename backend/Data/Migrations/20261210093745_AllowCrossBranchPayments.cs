using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace backend.Data.Migrations
{
    /// <inheritdoc />
    public partial class AllowCrossBranchPayments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Payments_Students_BranchId_StudentId",
                table: "Payments");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_Students_BranchId_Id",
                table: "Students");

            migrationBuilder.DropIndex(
                name: "IX_Payments_BranchId_StudentId",
                table: "Payments");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Payments_Reversal_Reason",
                table: "Payments");

            migrationBuilder.AddColumn<Guid>(
                name: "ReversalBranchId",
                table: "Payments",
                type: "uuid",
                nullable: true);

            // Existing rows never recorded where reversals were processed; preserve their prior report attribution.
            migrationBuilder.Sql(
                "UPDATE \"Payments\" SET \"ReversalBranchId\" = \"BranchId\" WHERE \"ReversedAtUtc\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Payments_ReversalBranchId_ReversedAtUtc",
                table: "Payments",
                columns: new[] { "ReversalBranchId", "ReversedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_Payments_StudentId",
                table: "Payments",
                column: "StudentId");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Payments_Reversal_Reason",
                table: "Payments",
                sql: "(\"ReversedAtUtc\" IS NULL AND \"ReversalReason\" IS NULL AND \"ReversalBranchId\" IS NULL) OR (\"ReversedAtUtc\" IS NOT NULL AND \"ReversalReason\" IS NOT NULL AND length(trim(\"ReversalReason\")) > 0 AND \"ReversalBranchId\" IS NOT NULL)");

            migrationBuilder.AddForeignKey(
                name: "FK_Payments_Branches_ReversalBranchId",
                table: "Payments",
                column: "ReversalBranchId",
                principalTable: "Branches",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Payments_Students_StudentId",
                table: "Payments",
                column: "StudentId",
                principalTable: "Students",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Payments_Branches_ReversalBranchId",
                table: "Payments");

            migrationBuilder.DropForeignKey(
                name: "FK_Payments_Students_StudentId",
                table: "Payments");

            migrationBuilder.DropIndex(
                name: "IX_Payments_ReversalBranchId_ReversedAtUtc",
                table: "Payments");

            migrationBuilder.DropIndex(
                name: "IX_Payments_StudentId",
                table: "Payments");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Payments_Reversal_Reason",
                table: "Payments");

            migrationBuilder.DropColumn(
                name: "ReversalBranchId",
                table: "Payments");

            migrationBuilder.AddUniqueConstraint(
                name: "AK_Students_BranchId_Id",
                table: "Students",
                columns: new[] { "BranchId", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_Payments_BranchId_StudentId",
                table: "Payments",
                columns: new[] { "BranchId", "StudentId" });

            migrationBuilder.AddCheckConstraint(
                name: "CK_Payments_Reversal_Reason",
                table: "Payments",
                sql: "(\"ReversedAtUtc\" IS NULL AND \"ReversalReason\" IS NULL) OR (\"ReversedAtUtc\" IS NOT NULL AND \"ReversalReason\" IS NOT NULL AND length(trim(\"ReversalReason\")) > 0)");

            migrationBuilder.AddForeignKey(
                name: "FK_Payments_Students_BranchId_StudentId",
                table: "Payments",
                columns: new[] { "BranchId", "StudentId" },
                principalTable: "Students",
                principalColumns: new[] { "BranchId", "Id" },
                onDelete: ReferentialAction.Restrict);
        }
    }
}
