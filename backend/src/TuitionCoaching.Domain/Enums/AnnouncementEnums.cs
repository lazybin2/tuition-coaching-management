namespace TuitionCoaching.Domain.Enums;

public enum AnnouncementAudience
{
    // ----- Owner / Teacher -----
    // All students (and their guardians) of the workspace. A teacher: all students of their own batches.
    Workspace = 1,
    Batch = 2,
    Students = 3,

    // ----- Platform Admin -----
    Everyone = 4,
    AccountTypes = 5,
    Users = 6
}

public enum FanOutStatus
{
    // A platform announcement still being delivered by the background job
    Pending = 1,
    Done = 2
}

// What a person can switch off. Verification, password reset, connection requests,
// payment receipts and the person's own reminders are never optional.
public enum NotificationCategory
{
    Announcements = 1,
    Exams = 2,
    Reports = 3,
    Fees = 4
}