using TuitionCoaching.Domain.Common;
using TuitionCoaching.Domain.Enums;

namespace TuitionCoaching.Domain.Entities;

// One in-app message for one person. The same row also drives the phone push.
// Not tenant filtered: students and guardians have no workspace in their token.
public class InboxItem : BaseEntity
{
    public Guid UserId { get; set; }
    public Guid? OrganizationId { get; set; }

    public InboxType Type { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Body { get; set; } = string.Empty;

    public bool IsRead { get; set; }
    public DateTime? ReadAt { get; set; }

    // Unique per user: the same event can never create two messages
    public string DedupeKey { get; set; } = string.Empty;

    public Guid? StudentId { get; set; }
    public Guid? BatchId { get; set; }

    // Phone push delivery
    public PushStatus Push { get; set; } = PushStatus.Pending;
    public int PushAttempts { get; set; }
    public DateTime PushNextAt { get; set; } = DateTime.UtcNow;
    public DateTime? PushLockedUntil { get; set; }
}

public class PushDevice : BaseEntity
{
    public Guid UserId { get; set; }

    // Expo push token, for example ExponentPushToken[xxxxxxxx]
    public string Token { get; set; } = string.Empty;

    public string Platform { get; set; } = "unknown";
    public string? DeviceName { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime LastSeenAt { get; set; } = DateTime.UtcNow;
}

// Built-in reminders of a teacher or owner, one row per person per workspace
public class ReminderSetting : BaseEntity
{
    public Guid UserId { get; set; }
    public Guid OrganizationId { get; set; }

    public bool DayTrackerEnabled { get; set; } = true;
    public TimeOnly DayTrackerTime { get; set; } = new(18, 0);

    public bool ReportEnabled { get; set; } = true;
    public TimeOnly ReportTime { get; set; } = new(20, 0);

    // true: only on class days. false: every day.
    public bool OnlyScheduledDays { get; set; } = true;

    public DateOnly? LastDayTrackerDate { get; set; }
    public DateOnly? LastReportDate { get; set; }
}

// A reminder the person writes for themselves
public class CustomReminder : BaseEntity
{
    public Guid UserId { get; set; }
    public Guid? OrganizationId { get; set; }

    public string Title { get; set; } = string.Empty;
    public string? Message { get; set; }
    public TimeOnly TimeOfDay { get; set; }

    // "Sat,Mon" or null for every day
    public string? WeekDays { get; set; }

    public bool IsActive { get; set; } = true;
    public DateOnly? LastFiredDate { get; set; }
}

// How reports of one batch are sent to guardians
public class ReportSchedule : TenantEntity
{
    public Guid BatchId { get; set; }
    public ReportScheduleMode Mode { get; set; } = ReportScheduleMode.Manual;
    public int? EveryDays { get; set; }
    public DateOnly? NextSendDate { get; set; }

    public bool SendEmail { get; set; } = true;
    public bool SendInApp { get; set; } = true;
}