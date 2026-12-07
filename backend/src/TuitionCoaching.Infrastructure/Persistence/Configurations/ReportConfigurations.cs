using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TuitionCoaching.Domain.Entities;

namespace TuitionCoaching.Infrastructure.Persistence.Configurations;

public class ReportColumnConfiguration : IEntityTypeConfiguration<ReportColumn>
{
    public void Configure(EntityTypeBuilder<ReportColumn> b)
    {
        b.ToTable("report_columns");
        b.Property(x => x.Name).IsRequired().HasMaxLength(60);
        b.Property(x => x.NameKey).IsRequired().HasMaxLength(60);

        // A column name is used once per batch
        b.HasIndex(x => new { x.BatchId, x.NameKey }).IsUnique();

        b.HasOne<Batch>().WithMany().HasForeignKey(x => x.BatchId).OnDelete(DeleteBehavior.Restrict);
    }
}

public class DailyReportConfiguration : IEntityTypeConfiguration<DailyReport>
{
    public void Configure(EntityTypeBuilder<DailyReport> b)
    {
        b.ToTable("daily_reports");
        b.Property(x => x.Remark).HasMaxLength(300);

        // One report per student per batch per date
        b.HasIndex(x => new { x.BatchId, x.StudentId, x.Date }).IsUnique();
        b.HasIndex(x => new { x.StudentId, x.Date });
        b.HasIndex(x => new { x.BatchId, x.Date });

        b.HasOne<Batch>().WithMany().HasForeignKey(x => x.BatchId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Student>().WithMany().HasForeignKey(x => x.StudentId).OnDelete(DeleteBehavior.Restrict);
    }
}

public class ReportValueConfiguration : IEntityTypeConfiguration<ReportValue>
{
    public void Configure(EntityTypeBuilder<ReportValue> b)
    {
        b.ToTable("report_values");
        b.Property(x => x.NumberValue).HasPrecision(12, 2);
        b.Property(x => x.TextValue).HasMaxLength(500);

        b.HasIndex(x => new { x.DailyReportId, x.ColumnId }).IsUnique();

        b.HasOne(x => x.DailyReport)
            .WithMany(r => r.Values)
            .HasForeignKey(x => x.DailyReportId)
            .OnDelete(DeleteBehavior.Cascade);

        b.HasOne<ReportColumn>().WithMany().HasForeignKey(x => x.ColumnId).OnDelete(DeleteBehavior.Restrict);
    }
}