using backend.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace backend.Data.Configurations;

// Restricts enrollment course selections to the student's own program.
public class StudentCourseConfiguration : IEntityTypeConfiguration<StudentCourse>
{
    // Applies the student-course snapshot key and same-program relationships.
    public void Configure(EntityTypeBuilder<StudentCourse> builder)
    {
        // Enforce positive historical fees and one row per selected course per student.
        builder.ToTable("StudentCourses", table =>
            table.HasCheckConstraint(
                "CK_StudentCourses_FeeAtEnrollment_Positive",
                "\"FeeAtEnrollment\" > 0"));

        builder.HasKey(studentCourse => new { studentCourse.StudentId, studentCourse.CourseId });

        // Match the enrollment's program as well as student ID to prevent cross-program courses.
        builder
            .HasOne(studentCourse => studentCourse.Student)
            .WithMany(student => student.Courses)
            .HasForeignKey(studentCourse => new { studentCourse.StudentId, studentCourse.ProgramId })
            .HasPrincipalKey(student => new { student.Id, student.ProgramId })
            .OnDelete(DeleteBehavior.Restrict);

        // Point to the course in that same program, not just a globally valid course ID.
        builder
            .HasOne(studentCourse => studentCourse.Course)
            .WithMany(course => course.StudentCourses)
            .HasForeignKey(studentCourse => new { studentCourse.ProgramId, studentCourse.CourseId })
            .HasPrincipalKey(course => new { course.TrainingProgramId, course.Id })
            .OnDelete(DeleteBehavior.Restrict);
    }
}
