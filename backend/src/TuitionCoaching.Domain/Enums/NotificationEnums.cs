namespace TuitionCoaching.Domain.Enums;

public enum NotificationChannel
{
    Email = 1
}

public enum NotificationType
{
    PaymentReceipt = 1,
    ProgressReport = 2,
    EmailVerification = 3,
    PasswordReset = 4,
    ConnectionRequest = 5,
    CycleCompleted = 6,
    ProgressDigest = 7,
    ExamScheduled = 8,
    ExamReminder = 9,
    Announcement = 10,
    ClassNotice = 11
}

public enum NotificationStatus
{
    Pending = 1,
    Sending = 2,
    Sent = 3,
    Failed = 4
}