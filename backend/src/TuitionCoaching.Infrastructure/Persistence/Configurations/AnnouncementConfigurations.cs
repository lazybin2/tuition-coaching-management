using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TuitionCoaching.Domain.Entities;
using TuitionCoaching.Infrastructure.Identity;

namespace TuitionCoaching.Infrastructure.Persistence.Configurations;

public class AnnouncementConfiguration : IEntityTypeConfiguration<Announcement>
{
    public void Configure(EntityTypeBuilder<Announcement> b)
    {
        b.ToTable("announcements");
        b.Property(x => x.SenderName).IsRequired().HasMaxLength(200);
        b.Property(x => x.Title).IsRequired().HasMaxLength(100);
        b.Property(x => x.Body).IsRequired().HasMaxLength(1000);
        b.Property(x => x.TargetTypes).HasMaxLength(100);

        b.HasIndex(x => new { x.OrganizationId, x.CreatedAt });
        b.HasIndex(x => new { x.SenderId, x.CreatedAt });

        // The fan-out job looks up unfinished platform announcements
        b.HasIndex(x => x.FanOutStatus);
    }
}

public class NotificationPreferenceConfiguration : IEntityTypeConfiguration<NotificationPreference>
{
    public void Configure(EntityTypeBuilder<NotificationPreference> b)
    {
        b.ToTable("notification_preferences");
        b.HasIndex(x => new { x.UserId, x.Category }).IsUnique();

        b.HasOne<ApplicationUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}