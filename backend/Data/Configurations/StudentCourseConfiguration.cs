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
        builder.ToTable("StudentCourses", table =>
            table.HasCheckConstraint(
                "CK_StudentCourses_FeeAtEnrollment_Positive",
                "\"FeeAtEnrollment\" > 0"));

        builder.HasKey(studentCourse => new { studentCourse.StudentId, studentCourse.CourseId });

        builder
            .HasOne(studentCourse => studentCourse.Student)
            .WithMany(student => student.Courses)
            .HasForeignKey(studentCourse => new { studentCourse.StudentId, studentCourse.ProgramId })
            .HasPrincipalKey(student => new { student.Id, student.ProgramId })
            .OnDelete(DeleteBehavior.Restrict);

        builder
            .HasOne(studentCourse => studentCourse.Course)
            .WithMany(course => course.StudentCourses)
            .HasForeignKey(studentCourse => new { studentCourse.ProgramId, studentCourse.CourseId })
            .HasPrincipalKey(course => new { course.TrainingProgramId, course.Id })
            .OnDelete(DeleteBehavior.Restrict);
    }
}
