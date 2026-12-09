using TuitionCoaching.Domain.Common;
using TuitionCoaching.Domain.Enums;

namespace TuitionCoaching.Domain.Entities;

// Not tenant filtered: platform announcements have no workspace (OrganizationId = null).
// Workspace code filters by OrganizationId by hand.
public class Announcement : BaseEntity
{
    public Guid? OrganizationId { get; set; }

    public Guid SenderId { get; set; }
    public string SenderName { get; set; } = string.Empty;

    public string Title { get; set; } = string.Empty;
    public string Body { get; set; } = string.Empty;

    public AnnouncementAudience Audience { get; set; }
    public Guid? BatchId { get; set; }

    // AccountTypes audience: "Student,Guardian"
    public string? TargetTypes { get; set; }

    public bool SendInApp { get; set; } = true;
    public bool SendEmail { get; set; }

    // An important notice ignores the notification preferences of the people
    public bool IsImportant { get; set; }

    // Workspace: number of students. Platform: number of users reached so far.
    public int AudienceSize { get; set; }
    public int InAppCount { get; set; }
    public int EmailCount { get; set; }

    // Platform announcements to many people are delivered in chunks by the background job
    public FanOutStatus FanOutStatus { get; set; } = FanOutStatus.Done;
    public Guid? CursorUserId { get; set; }
    public DateTime? LockedUntil { get; set; }
}

// A row exists only when a person switched something off. No row = everything is on.
public class NotificationPreference : BaseEntity
{
    public Guid UserId { get; set; }
    public NotificationCategory Category { get; set; }

    public bool InApp { get; set; } = true;
    public bool Push { get; set; } = true;
    public bool Email { get; set; } = true;
}