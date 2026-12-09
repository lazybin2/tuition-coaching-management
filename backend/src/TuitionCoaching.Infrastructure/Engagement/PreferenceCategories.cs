using TuitionCoaching.Domain.Enums;

namespace TuitionCoaching.Infrastructure.Engagement;

// Decides which messages a person can switch off. null = the message is always sent.
public static class PreferenceCategories
{
    public static NotificationCategory? Of(InboxType type) => type switch
    {
        InboxType.Announcement or InboxType.PlatformNotice or InboxType.ClassNotice => NotificationCategory.Announcements,
        InboxType.ExamScheduled or InboxType.ExamReminder or InboxType.ExamCancelled => NotificationCategory.Exams,
        InboxType.ReportDigest => NotificationCategory.Reports,
        InboxType.CycleCompleted => NotificationCategory.Fees,
        _ => null
    };

    public static NotificationCategory? Of(NotificationType type) => type switch
    {
        NotificationType.Announcement or NotificationType.ClassNotice => NotificationCategory.Announcements,
        NotificationType.ExamScheduled or NotificationType.ExamReminder => NotificationCategory.Exams,
        NotificationType.ProgressReport or NotificationType.ProgressDigest => NotificationCategory.Reports,
        NotificationType.CycleCompleted => NotificationCategory.Fees,
        _ => null
    };

    public static string Label(NotificationCategory category) => category switch
    {
        NotificationCategory.Announcements => "ঘোষণা",
        NotificationCategory.Exams => "পরীক্ষা",
        NotificationCategory.Reports => "প্রতিবেদন",
        _ => "ফি"
    };
}