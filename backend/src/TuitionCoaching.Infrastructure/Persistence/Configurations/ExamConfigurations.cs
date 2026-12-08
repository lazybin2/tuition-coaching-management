using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TuitionCoaching.Domain.Entities;

namespace TuitionCoaching.Infrastructure.Persistence.Configurations;

public class ExamConfiguration : IEntityTypeConfiguration<Exam>
{
    public void Configure(EntityTypeBuilder<Exam> b)
    {
        b.ToTable("exams");
        b.Property(x => x.Title).IsRequired().HasMaxLength(200);
        b.Property(x => x.TotalMarks).HasPrecision(8, 2);
        b.HasIndex(x => new { x.BatchId, x.Date });
        b.Property(x => x.Subject).HasMaxLength(100);
        b.Property(x => x.Syllabus).HasMaxLength(2000);
        b.Property(x => x.Location).HasMaxLength(200);

        // The reminder job looks up upcoming exams by date
        b.HasIndex(x => new { x.Date, x.IsCancelled });

        b.HasOne(x => x.Batch)
            .WithMany()
            .HasForeignKey(x => x.BatchId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public class ExamTopicConfiguration : IEntityTypeConfiguration<ExamTopic>
{
    public void Configure(EntityTypeBuilder<ExamTopic> b)
    {
        b.ToTable("exam_topics");
        b.Property(x => x.Name).IsRequired().HasMaxLength(100);
        b.Property(x => x.MaxMarks).HasPrecision(8, 2);

        b.HasOne(x => x.Exam)
            .WithMany(e => e.Topics)
            .HasForeignKey(x => x.ExamId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public class ExamResultConfiguration : IEntityTypeConfiguration<ExamResult>
{
    public void Configure(EntityTypeBuilder<ExamResult> b)
    {
        b.ToTable("exam_results");
        b.Property(x => x.Marks).HasPrecision(8, 2);

        // One result per student per exam
        b.HasIndex(x => new { x.ExamId, x.StudentId }).IsUnique();
        b.HasIndex(x => x.StudentId);

        b.HasOne(x => x.Exam)
            .WithMany(e => e.Results)
            .HasForeignKey(x => x.ExamId)
            .OnDelete(DeleteBehavior.Cascade);

        b.HasOne(x => x.Student)
            .WithMany()
            .HasForeignKey(x => x.StudentId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public class ExamTopicMarkConfiguration : IEntityTypeConfiguration<ExamTopicMark>
{
    public void Configure(EntityTypeBuilder<ExamTopicMark> b)
    {
        b.ToTable("exam_topic_marks");
        b.Property(x => x.Marks).HasPrecision(8, 2);
        b.HasIndex(x => new { x.ExamResultId, x.ExamTopicId }).IsUnique();

        b.HasOne(x => x.ExamResult)
            .WithMany(r => r.TopicMarks)
            .HasForeignKey(x => x.ExamResultId)
            .OnDelete(DeleteBehavior.Cascade);

        b.HasOne(x => x.ExamTopic)
            .WithMany()
            .HasForeignKey(x => x.ExamTopicId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}