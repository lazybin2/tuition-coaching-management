using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TuitionCoaching.Domain.Entities;

namespace TuitionCoaching.Infrastructure.Persistence.Configurations;

public class ClassHolidayConfiguration : IEntityTypeConfiguration<ClassHoliday>
{
    public void Configure(EntityTypeBuilder<ClassHoliday> b)
    {
        b.ToTable("class_holidays");
        b.Property(x => x.Reason).HasMaxLength(200);

        // One holiday per date for the institution, and one cancellation per date per batch.
        // Two partial indexes, because a NULL BatchId is never "equal" to another NULL.
        b.HasIndex(x => new { x.OrganizationId, x.Date }).IsUnique().HasFilter("\"BatchId\" IS NULL");
        b.HasIndex(x => new { x.BatchId, x.Date }).IsUnique().HasFilter("\"BatchId\" IS NOT NULL");

        // The reminder job and the tracker job look up by date
        b.HasIndex(x => new { x.AppliedAt, x.Date });

        b.HasOne<Batch>().WithMany().HasForeignKey(x => x.BatchId).OnDelete(DeleteBehavior.Restrict);
    }
}