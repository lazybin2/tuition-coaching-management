using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TuitionCoaching.Domain.Entities;
using TuitionCoaching.Infrastructure.Identity;

namespace TuitionCoaching.Infrastructure.Persistence.Configurations;

public class InboxItemConfiguration : IEntityTypeConfiguration<InboxItem>
{
    public void Configure(EntityTypeBuilder<InboxItem> b)
    {
        b.ToTable("inbox_items");
        b.Property(x => x.Title).IsRequired().HasMaxLength(200);
        b.Property(x => x.Body).IsRequired().HasMaxLength(1000);
        b.Property(x => x.DedupeKey).IsRequired().HasMaxLength(100);

        b.HasIndex(x => new { x.UserId, x.DedupeKey }).IsUnique();
        b.HasIndex(x => new { x.UserId, x.IsRead, x.CreatedAt });

        // The push worker looks up waiting messages by status and time
        b.HasIndex(x => new { x.Push, x.PushNextAt });

        b.HasOne<ApplicationUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}

public class PushDeviceConfiguration : IEntityTypeConfiguration<PushDevice>
{
    public void Configure(EntityTypeBuilder<PushDevice> b)
    {
        b.ToTable("push_devices");
        b.Property(x => x.Token).IsRequired().HasMaxLength(200);
        b.Property(x => x.Platform).IsRequired().HasMaxLength(20);
        b.Property(x => x.DeviceName).HasMaxLength(100);

        b.HasIndex(x => x.Token).IsUnique();
        b.HasIndex(x => x.UserId);

        b.HasOne<ApplicationUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}

public class ReminderSettingConfiguration : IEntityTypeConfiguration<ReminderSetting>
{
    public void Configure(EntityTypeBuilder<ReminderSetting> b)
    {
        b.ToTable("reminder_settings");
        b.HasIndex(x => new { x.UserId, x.OrganizationId }).IsUnique();

        b.HasOne<ApplicationUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}

public class CustomReminderConfiguration : IEntityTypeConfiguration<CustomReminder>
{
    public void Configure(EntityTypeBuilder<CustomReminder> b)
    {
        b.ToTable("custom_reminders");
        b.Property(x => x.Title).IsRequired().HasMaxLength(100);
        b.Property(x => x.Message).HasMaxLength(300);
        b.Property(x => x.WeekDays).HasMaxLength(30);
        b.HasIndex(x => x.UserId);

        b.HasOne<ApplicationUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}

public class ReportScheduleConfiguration : IEntityTypeConfiguration<ReportSchedule>
{
    public void Configure(EntityTypeBuilder<ReportSchedule> b)
    {
        b.ToTable("report_schedules");
        b.HasIndex(x => x.BatchId).IsUnique();
        b.HasIndex(x => new { x.Mode, x.NextSendDate });

        b.HasOne<Batch>().WithMany().HasForeignKey(x => x.BatchId).OnDelete(DeleteBehavior.Restrict);
    }
}