using TuitionCoaching.Application.Common;

namespace TuitionCoaching.Application.Notifications;

public interface INotificationService
{
    // Called after every successful payment. Never throws: a message problem must not break a payment.
    Task QueuePaymentReceiptAsync(Guid paymentId, CancellationToken ct);

    Task<Result<QueuedNotificationDto>> QueueReportEmailAsync(Guid studentId, CancellationToken ct);

    Task<Result<WhatsAppLinkDto>> GetPaymentWhatsAppAsync(Guid paymentId, CancellationToken ct);
    Task<Result<WhatsAppLinkDto>> GetReportWhatsAppAsync(Guid studentId, CancellationToken ct);
    Task<Result<WhatsAppLinkDto>> GetDueReminderWhatsAppAsync(Guid feeId, CancellationToken ct);

    Task<Result<PagedResult<NotificationDto>>> ListAsync(NotificationListQuery query, CancellationToken ct);
}