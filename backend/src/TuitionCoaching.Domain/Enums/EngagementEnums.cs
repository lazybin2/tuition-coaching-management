namespace TuitionCoaching.Domain.Enums;

public enum InboxType
{
    Generic = 0,
    CycleCompleted = 1,
    ReportDigest = 2,
    ClassDayReminder = 3,
    ReportReminder = 4,
    CustomReminder = 5,
    Test = 6,
    ExamScheduled = 7,
    ExamReminder = 8,
    ExamCancelled = 9,
    Announcement = 10,
    PlatformNotice = 11,
    ClassNotice = 12
}

public enum PushStatus
{
    None = 0,
    Pending = 1,
    Sending = 2,
    Sent = 3,
    Failed = 4,
    NoDevice = 5
}

public enum ReportScheduleMode
{
    // The teacher sends reports by hand
    Manual = 1,

    // Every N days
    EveryNDays = 2,

    // The report is attached to the "cycle finished" message
    CycleEnd = 3
}