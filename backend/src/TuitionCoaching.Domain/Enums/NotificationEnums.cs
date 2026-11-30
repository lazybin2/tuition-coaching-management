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
    PasswordReset = 4
}

public enum NotificationStatus
{
    Pending = 1,
    Sending = 2,
    Sent = 3,
    Failed = 4
}