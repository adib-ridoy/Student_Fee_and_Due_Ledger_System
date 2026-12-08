using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace backend.Data.Migrations
{
    /// <inheritdoc />
    public partial class InitialCreate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Branches",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    Code = table.Column<string>(type: "character varying(2)", maxLength: 2, nullable: false),
                    NextReceiptSequence = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Branches", x => x.Id);
                    table.CheckConstraint("CK_Branches_Code_Format", "\"Code\" ~ '^(0[1-9]|[1-9][0-9])$'");
                    table.CheckConstraint("CK_Branches_ReceiptSequence_Range", "\"NextReceiptSequence\" BETWEEN 1 AND 100000000");
                });

            migrationBuilder.CreateTable(
                name: "Programs",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    BranchId = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Programs", x => x.Id);
                    table.UniqueConstraint("AK_Programs_BranchId_Id", x => new { x.BranchId, x.Id });
                    table.ForeignKey(
                        name: "FK_Programs_Branches_BranchId",
                        column: x => x.BranchId,
                        principalTable: "Branches",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Courses",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TrainingProgramId = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    CurrentFee = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Courses", x => x.Id);
                    table.UniqueConstraint("AK_Courses_TrainingProgramId_Id", x => new { x.TrainingProgramId, x.Id });
                    table.CheckConstraint("CK_Courses_CurrentFee_Positive", "\"CurrentFee\" > 0");
                    table.ForeignKey(
                        name: "FK_Courses_Programs_TrainingProgramId",
                        column: x => x.TrainingProgramId,
                        principalTable: "Programs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Students",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    BranchId = table.Column<Guid>(type: "uuid", nullable: false),
                    ProgramId = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    Mobile = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    DiscountPercent = table.Column<decimal>(type: "numeric(5,2)", precision: 5, scale: 2, nullable: false),
                    TotalFeeAtEnrollment = table.Column<int>(type: "integer", nullable: false),
                    DiscountAmount = table.Column<int>(type: "integer", nullable: false),
                    PayableAmount = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Students", x => x.Id);
                    table.UniqueConstraint("AK_Students_BranchId_Id", x => new { x.BranchId, x.Id });
                    table.UniqueConstraint("AK_Students_Id_ProgramId", x => new { x.Id, x.ProgramId });
                    table.CheckConstraint("CK_Students_DiscountPercent_Range", "\"DiscountPercent\" BETWEEN 0 AND 100");
                    table.CheckConstraint("CK_Students_FeeAmounts_NonNegative", "\"TotalFeeAtEnrollment\" >= 0 AND \"DiscountAmount\" BETWEEN 0 AND \"TotalFeeAtEnrollment\" AND \"PayableAmount\" = \"TotalFeeAtEnrollment\" - \"DiscountAmount\"");
                    table.ForeignKey(
                        name: "FK_Students_Branches_BranchId",
                        column: x => x.BranchId,
                        principalTable: "Branches",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Students_Programs_BranchId_ProgramId",
                        columns: x => new { x.BranchId, x.ProgramId },
                        principalTable: "Programs",
                        principalColumns: new[] { "BranchId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Payments",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    StudentId = table.Column<Guid>(type: "uuid", nullable: false),
                    BranchId = table.Column<Guid>(type: "uuid", nullable: false),
                    Amount = table.Column<int>(type: "integer", nullable: false),
                    ReceivedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ReceiptNumber = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    ReversedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    ReversalReason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Payments", x => x.Id);
                    table.CheckConstraint("CK_Payments_Amount_Positive", "\"Amount\" > 0");
                    table.CheckConstraint("CK_Payments_ReceiptNumber_Format", "\"ReceiptNumber\" ~ '^[0-9]{10}$'");
                    table.CheckConstraint("CK_Payments_Reversal_After_Receipt", "\"ReversedAtUtc\" IS NULL OR \"ReversedAtUtc\" >= \"ReceivedAtUtc\"");
                    table.CheckConstraint("CK_Payments_Reversal_Reason", "(\"ReversedAtUtc\" IS NULL AND \"ReversalReason\" IS NULL) OR (\"ReversedAtUtc\" IS NOT NULL AND \"ReversalReason\" IS NOT NULL AND length(trim(\"ReversalReason\")) > 0)");
                    table.ForeignKey(
                        name: "FK_Payments_Branches_BranchId",
                        column: x => x.BranchId,
                        principalTable: "Branches",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Payments_Students_BranchId_StudentId",
                        columns: x => new { x.BranchId, x.StudentId },
                        principalTable: "Students",
                        principalColumns: new[] { "BranchId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "StudentCourses",
                columns: table => new
                {
                    StudentId = table.Column<Guid>(type: "uuid", nullable: false),
                    CourseId = table.Column<Guid>(type: "uuid", nullable: false),
                    ProgramId = table.Column<Guid>(type: "uuid", nullable: false),
                    FeeAtEnrollment = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StudentCourses", x => new { x.StudentId, x.CourseId });
                    table.CheckConstraint("CK_StudentCourses_FeeAtEnrollment_Positive", "\"FeeAtEnrollment\" > 0");
                    table.ForeignKey(
                        name: "FK_StudentCourses_Courses_ProgramId_CourseId",
                        columns: x => new { x.ProgramId, x.CourseId },
                        principalTable: "Courses",
                        principalColumns: new[] { "TrainingProgramId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_StudentCourses_Students_StudentId_ProgramId",
                        columns: x => new { x.StudentId, x.ProgramId },
                        principalTable: "Students",
                        principalColumns: new[] { "Id", "ProgramId" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Branches_Code",
                table: "Branches",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Courses_TrainingProgramId_Name",
                table: "Courses",
                columns: new[] { "TrainingProgramId", "Name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Payments_BranchId_ReceivedAtUtc",
                table: "Payments",
                columns: new[] { "BranchId", "ReceivedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_Payments_BranchId_StudentId",
                table: "Payments",
                columns: new[] { "BranchId", "StudentId" });

            migrationBuilder.CreateIndex(
                name: "IX_Payments_ReceiptNumber",
                table: "Payments",
                column: "ReceiptNumber",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Programs_BranchId_Name",
                table: "Programs",
                columns: new[] { "BranchId", "Name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_StudentCourses_ProgramId_CourseId",
                table: "StudentCourses",
                columns: new[] { "ProgramId", "CourseId" });

            migrationBuilder.CreateIndex(
                name: "IX_StudentCourses_StudentId_ProgramId",
                table: "StudentCourses",
                columns: new[] { "StudentId", "ProgramId" });

            migrationBuilder.CreateIndex(
                name: "IX_Students_BranchId_ProgramId",
                table: "Students",
                columns: new[] { "BranchId", "ProgramId" });

            migrationBuilder.CreateIndex(
                name: "IX_Students_Mobile",
                table: "Students",
                column: "Mobile");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Payments");

            migrationBuilder.DropTable(
                name: "StudentCourses");

            migrationBuilder.DropTable(
                name: "Courses");

            migrationBuilder.DropTable(
                name: "Students");

            migrationBuilder.DropTable(
                name: "Programs");

            migrationBuilder.DropTable(
                name: "Branches");
        }
    }
}
