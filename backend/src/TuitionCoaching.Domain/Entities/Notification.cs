using TuitionCoaching.Domain.Common;
using TuitionCoaching.Domain.Enums;

namespace TuitionCoaching.Domain.Entities;

// Outbox row: a message waiting to be sent by the background worker
public class Notification : TenantEntity
{
    public NotificationChannel Channel { get; set; } = NotificationChannel.Email;
    public NotificationType Type { get; set; }

    public string ToAddress { get; set; } = string.Empty;
    public string Subject { get; set; } = string.Empty;
    public string Body { get; set; } = string.Empty;

    public NotificationStatus Status { get; set; } = NotificationStatus.Pending;
    public int Attempts { get; set; }
    public DateTime NextAttemptAt { get; set; } = DateTime.UtcNow;

    // While a worker is sending, the row is locked until this time
    public DateTime? LockedUntil { get; set; }
    public DateTime? SentAt { get; set; }
    public string? LastError { get; set; }

    // Unique key that stops the same message from being queued twice
    public string DedupeKey { get; set; } = string.Empty;

    public Guid? StudentId { get; set; }
}