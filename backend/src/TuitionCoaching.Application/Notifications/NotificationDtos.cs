using TuitionCoaching.Application.Common;
using TuitionCoaching.Domain.Enums;

namespace TuitionCoaching.Application.Notifications;

// Open Url in a browser: WhatsApp starts with the message already typed
public record WhatsAppLinkDto(string Phone, string Message, string Url);

public record QueuedNotificationDto(Guid Id, string Status);

public record NotificationDto(
    Guid Id,
    NotificationType Type,
    NotificationChannel Channel,
    string ToAddress,
    string Subject,
    NotificationStatus Status,
    int Attempts,
    string? LastError,
    DateTime CreatedAt,
    DateTime? SentAt);

public class NotificationListQuery
{
    public NotificationStatus? Status { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = QueryHelpers.DefaultPageSize;
}