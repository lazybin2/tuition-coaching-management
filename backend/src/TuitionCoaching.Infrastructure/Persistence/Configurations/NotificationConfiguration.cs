using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TuitionCoaching.Domain.Entities;

namespace TuitionCoaching.Infrastructure.Persistence.Configurations;

public class NotificationConfiguration : IEntityTypeConfiguration<Notification>
{
    public void Configure(EntityTypeBuilder<Notification> b)
    {
        b.ToTable("notifications");
        b.Property(x => x.ToAddress).IsRequired().HasMaxLength(254);
        b.Property(x => x.Subject).IsRequired().HasMaxLength(300);
        b.Property(x => x.Body).IsRequired().HasMaxLength(4000);
        b.Property(x => x.LastError).HasMaxLength(500);
        b.Property(x => x.DedupeKey).IsRequired().HasMaxLength(100);

        b.HasIndex(x => x.DedupeKey).IsUnique();

        // The worker looks up pending messages by status and time
        b.HasIndex(x => new { x.Status, x.NextAttemptAt });
    }
}