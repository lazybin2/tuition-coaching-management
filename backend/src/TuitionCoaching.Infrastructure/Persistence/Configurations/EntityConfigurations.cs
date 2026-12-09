using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TuitionCoaching.Domain.Entities;

namespace TuitionCoaching.Infrastructure.Persistence.Configurations;

public class OrganizationConfiguration : IEntityTypeConfiguration<Organization>
{
    public void Configure(EntityTypeBuilder<Organization> b)
    {
        b.ToTable("organizations");
        b.Property(x => x.Name).IsRequired().HasMaxLength(200);
        b.Property(x => x.Phone).IsRequired().HasMaxLength(20);
        b.Property(x => x.Address).HasMaxLength(500);
        b.Property(x => x.SiblingDiscountPercent).HasPrecision(5, 2);
    }
}

public class StudentConfiguration : IEntityTypeConfiguration<Student>
{
    public void Configure(EntityTypeBuilder<Student> b)
    {
        b.ToTable("students");
        b.Property(x => x.Name).IsRequired().HasMaxLength(200);
        b.Property(x => x.ClassName).IsRequired().HasMaxLength(50);
        b.Property(x => x.School).HasMaxLength(200);
        b.Property(x => x.GuardianName).IsRequired().HasMaxLength(200);
        b.Property(x => x.GuardianPhone).IsRequired().HasMaxLength(20);
        b.Property(x => x.GuardianEmail).HasMaxLength(254);
        b.Property(x => x.PhotoUrl).HasMaxLength(500);
        b.Property(x => x.ParentToken).IsRequired().HasMaxLength(100);

        // Guardian report link token must be unique
        b.HasIndex(x => x.ParentToken).IsUnique();
    }
}

public class StudentGuardianConfiguration : IEntityTypeConfiguration<StudentGuardian>
{
    public void Configure(EntityTypeBuilder<StudentGuardian> b)
    {
        b.ToTable("student_guardians");
        b.HasIndex(x => new { x.GuardianUserId, x.StudentId }).IsUnique();

        b.HasOne(x => x.Student)
            .WithMany(s => s.StudentGuardians)
            .HasForeignKey(x => x.StudentId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public class BatchConfiguration : IEntityTypeConfiguration<Batch>
{
    public void Configure(EntityTypeBuilder<Batch> b)
    {
        b.ToTable("batches");
        b.Property(x => x.Name).IsRequired().HasMaxLength(200);
        b.Property(x => x.Subject).IsRequired().HasMaxLength(100);
        b.Property(x => x.ClassName).IsRequired().HasMaxLength(50);
        b.Property(x => x.Days).HasMaxLength(50);
        b.Property(x => x.MonthlyFee).HasPrecision(18, 2);
    }
}

public class EnrollmentConfiguration : IEntityTypeConfiguration<Enrollment>
{
    public void Configure(EntityTypeBuilder<Enrollment> b)
    {
        b.ToTable("enrollments");
        b.Property(x => x.Discount).HasPrecision(18, 2);

        // A student can join the same batch only once
        b.HasIndex(x => new { x.StudentId, x.BatchId }).IsUnique();

        b.HasOne(x => x.Student)
            .WithMany(s => s.Enrollments)
            .HasForeignKey(x => x.StudentId)
            .OnDelete(DeleteBehavior.Restrict);

        b.HasOne(x => x.Batch)
            .WithMany(bt => bt.Enrollments)
            .HasForeignKey(x => x.BatchId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public class ClassSessionConfiguration : IEntityTypeConfiguration<ClassSession>
{
    public void Configure(EntityTypeBuilder<ClassSession> b)
    {
        b.ToTable("class_sessions");
        b.Property(x => x.Topic).IsRequired().HasMaxLength(300);
        b.Property(x => x.Homework).HasMaxLength(1000);
        b.Property(x => x.Note).HasMaxLength(1000);
        b.HasIndex(x => new { x.BatchId, x.Date });

        b.HasOne(x => x.Batch)
            .WithMany(bt => bt.ClassSessions)
            .HasForeignKey(x => x.BatchId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public class AttendanceConfiguration : IEntityTypeConfiguration<Attendance>
{
    public void Configure(EntityTypeBuilder<Attendance> b)
    {
        b.ToTable("attendances");

        // One attendance record per student per class
        b.HasIndex(x => new { x.ClassSessionId, x.StudentId }).IsUnique();

        b.HasOne(x => x.ClassSession)
            .WithMany(c => c.Attendances)
            .HasForeignKey(x => x.ClassSessionId)
            .OnDelete(DeleteBehavior.Cascade);

        b.HasOne(x => x.Student)
            .WithMany()
            .HasForeignKey(x => x.StudentId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public class FeeConfiguration : IEntityTypeConfiguration<Fee>
{
    public void Configure(EntityTypeBuilder<Fee> b)
    {
        b.ToTable("fees");
        b.Property(x => x.Amount).HasPrecision(18, 2);
        b.Property(x => x.Discount).HasPrecision(18, 2);

        // One calendar-month fee per enrollment per month. Cycle fees are separate.
        b.HasIndex(x => new { x.EnrollmentId, x.Month }).IsUnique().HasFilter("\"CycleId\" IS NULL");

        // One fee per tuition cycle
        b.HasIndex(x => x.CycleId).IsUnique().HasFilter("\"CycleId\" IS NOT NULL");

        b.HasOne(x => x.Enrollment)
            .WithMany(e => e.Fees)
            .HasForeignKey(x => x.EnrollmentId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public class PaymentConfiguration : IEntityTypeConfiguration<Payment>
{
    public void Configure(EntityTypeBuilder<Payment> b)
    {
        b.ToTable("payments");
        b.Property(x => x.Amount).HasPrecision(18, 2);
        b.Property(x => x.TransactionId).HasMaxLength(100);
        b.Property(x => x.ReceiptNo).IsRequired().HasMaxLength(50);
        b.HasIndex(x => x.ReceiptNo).IsUnique();

        b.HasOne(x => x.Fee)
            .WithMany(f => f.Payments)
            .HasForeignKey(x => x.FeeId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public class SyllabusTopicConfiguration : IEntityTypeConfiguration<SyllabusTopic>
{
    public void Configure(EntityTypeBuilder<SyllabusTopic> b)
    {
        b.ToTable("syllabus_topics");
        b.Property(x => x.Chapter).IsRequired().HasMaxLength(200);
        b.Property(x => x.Title).IsRequired().HasMaxLength(300);

        b.HasOne(x => x.Batch)
            .WithMany(bt => bt.SyllabusTopics)
            .HasForeignKey(x => x.BatchId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}