using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TuitionCoaching.Application.Common;
using TuitionCoaching.Application.Notifications;
using TuitionCoaching.Application.Portal;
using TuitionCoaching.Domain.Entities;
using TuitionCoaching.Domain.Enums;
using TuitionCoaching.Infrastructure.Payments;
using TuitionCoaching.Infrastructure.Persistence;

namespace TuitionCoaching.Infrastructure.Notifications;

public class NotificationService : INotificationService
{
    private const int MaxWhatsAppLength = 3500;

    private sealed record PaymentInfo(
        Guid OrganizationId, string Institution, Guid StudentId, string StudentName,
        string GuardianPhone, string? GuardianEmail, string ReceiptNo, decimal Amount,
        PaymentMethod Method, DateOnly FeeMonth, decimal Balance);

    private sealed record ReportMessage(
        Guid OrganizationId, string Phone, string? Email, string Subject, string Body);

    private readonly AppDbContext _db;
    private readonly IPortalService _portal;
    private readonly PaymentSettings _settings;
    private readonly ILogger<NotificationService> _logger;

    public NotificationService(
        AppDbContext db, IPortalService portal, IOptions<PaymentSettings> settings,
        ILogger<NotificationService> logger)
    {
        _db = db;
        _portal = portal;
        _settings = settings.Value;
        _logger = logger;
    }

    // ---------- Payment receipt (email, automatic) ----------

    public async Task QueuePaymentReceiptAsync(Guid paymentId, CancellationToken ct)
    {
        Notification? notification = null;

        try
        {
            // Also called from gateway callbacks where nobody is logged in, so filters are bypassed
            var info = await LoadPaymentAsync(paymentId, ignoreFilters: true, ct);
            if (info is null || string.IsNullOrWhiteSpace(info.GuardianEmail)) return;

            var (subject, body) = MessageTemplates.PaymentReceipt(
                info.Institution, info.StudentName, info.ReceiptNo, info.Amount, info.Method,
                info.FeeMonth, info.Balance, VerifyUrl(info.ReceiptNo));

            notification = new Notification
            {
                OrganizationId = info.OrganizationId,
                StudentId = info.StudentId,
                Type = NotificationType.PaymentReceipt,
                ToAddress = info.GuardianEmail!,
                Subject = subject,
                Body = body,
                DedupeKey = $"payment:{paymentId}"
            };

            _db.Notifications.Add(notification);
            await _db.SaveChangesAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Duplicate key (already queued) or any other problem: the payment itself is already safe
            if (notification is not null) _db.Entry(notification).State = EntityState.Detached;
            _logger.LogWarning(ex, "Could not queue receipt email for payment {PaymentId}", paymentId);
        }
    }

    // ---------- Report email (on demand) ----------

    public async Task<Result<QueuedNotificationDto>> QueueReportEmailAsync(Guid studentId, CancellationToken ct)
    {
        var built = await BuildReportAsync(studentId, ct);
        if (!built.Succeeded) return Result<QueuedNotificationDto>.Failure(built.ErrorCode!, built.ErrorMessage!);

        var m = built.Value!;
        if (string.IsNullOrWhiteSpace(m.Email))
            return Failures.Validation<QueuedNotificationDto>("Guardian email is not set for this student.");

        var notification = new Notification
        {
            OrganizationId = m.OrganizationId,
            StudentId = studentId,
            Type = NotificationType.ProgressReport,
            ToAddress = m.Email!,
            Subject = m.Subject,
            Body = m.Body,
            // At most one report email per student per day
            DedupeKey = $"report:{studentId}:{BdTime.Today:yyyyMMdd}"
        };

        _db.Notifications.Add(notification);

        try
        {
            await _db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            _db.Entry(notification).State = EntityState.Detached;
            return Failures.Conflict<QueuedNotificationDto>("A report email was already queued for this student today.");
        }

        return Result<QueuedNotificationDto>.Success(
            new QueuedNotificationDto(notification.Id, notification.Status.ToString()));
    }

    // ---------- WhatsApp links ----------

    public async Task<Result<WhatsAppLinkDto>> GetPaymentWhatsAppAsync(Guid paymentId, CancellationToken ct)
    {
        // Tenant filter is automatic: another institution's payment is "not found"
        var info = await LoadPaymentAsync(paymentId, ignoreFilters: false, ct);
        if (info is null) return Failures.NotFound<WhatsAppLinkDto>("Payment");

        var (_, body) = MessageTemplates.PaymentReceipt(
            info.Institution, info.StudentName, info.ReceiptNo, info.Amount, info.Method,
            info.FeeMonth, info.Balance, VerifyUrl(info.ReceiptNo));

        return Result<WhatsAppLinkDto>.Success(Link(info.GuardianPhone, body));
    }

    public async Task<Result<WhatsAppLinkDto>> GetReportWhatsAppAsync(Guid studentId, CancellationToken ct)
    {
        var built = await BuildReportAsync(studentId, ct);
        if (!built.Succeeded) return Result<WhatsAppLinkDto>.Failure(built.ErrorCode!, built.ErrorMessage!);

        return Result<WhatsAppLinkDto>.Success(Link(built.Value!.Phone, built.Value.Body));
    }

    public async Task<Result<WhatsAppLinkDto>> GetDueReminderWhatsAppAsync(Guid feeId, CancellationToken ct)
    {
        var fee = await _db.Fees.AsNoTracking()
            .Where(f => f.Id == feeId)
            .Select(f => new
            {
                f.OrganizationId,
                f.Month,
                f.DueDate,
                Student = f.Enrollment.Student.Name,
                Phone = f.Enrollment.Student.GuardianPhone,
                Balance = f.Amount - f.Discount - f.Payments.Sum(p => p.Amount)
            })
            .FirstOrDefaultAsync(ct);

        if (fee is null) return Failures.NotFound<WhatsAppLinkDto>("Fee");
        if (fee.Balance <= 0) return Failures.Validation<WhatsAppLinkDto>("This fee is already fully paid.");

        var institution = await InstitutionAsync(fee.OrganizationId, ct);
        var message = MessageTemplates.DueReminder(institution, fee.Student, fee.Month, fee.Balance, fee.DueDate);

        return Result<WhatsAppLinkDto>.Success(Link(fee.Phone, message));
    }

    // ---------- History ----------

    public async Task<Result<PagedResult<NotificationDto>>> ListAsync(NotificationListQuery query, CancellationToken ct)
    {
        var (page, pageSize) = QueryHelpers.NormalizePaging(query.Page, query.PageSize);

        var q = _db.Notifications.AsNoTracking().AsQueryable();
        if (query.Status is { } status) q = q.Where(n => n.Status == status);

        var total = await q.CountAsync(ct);

        var items = await q
            .OrderByDescending(n => n.CreatedAt).ThenBy(n => n.Id)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(n => new NotificationDto(
                n.Id, n.Type, n.Channel, n.ToAddress, n.Subject, n.Status,
                n.Attempts, n.LastError, n.CreatedAt, n.SentAt))
            .ToListAsync(ct);

        return Result<PagedResult<NotificationDto>>.Success(new PagedResult<NotificationDto>(items, page, pageSize, total));
    }

    // ---------- Helpers ----------

    private string VerifyUrl(string receiptNo)
        => $"{_settings.FrontendBaseUrl.TrimEnd('/')}/verify/{receiptNo}";

    private static WhatsAppLinkDto Link(string phone, string message)
    {
        if (message.Length > MaxWhatsAppLength) message = message[..MaxWhatsAppLength];
        return new WhatsAppLinkDto(WhatsAppLink.ToInternational(phone), message, WhatsAppLink.Build(phone, message));
    }

    private async Task<string> InstitutionAsync(Guid organizationId, CancellationToken ct)
        => await _db.Organizations.AsNoTracking()
            .Where(o => o.Id == organizationId)
            .Select(o => o.Name)
            .FirstOrDefaultAsync(ct) ?? string.Empty;

    private async Task<PaymentInfo?> LoadPaymentAsync(Guid paymentId, bool ignoreFilters, CancellationToken ct)
    {
        var q = _db.Payments.AsNoTracking();
        if (ignoreFilters) q = q.IgnoreQueryFilters();

        var row = await q
            .Where(p => p.Id == paymentId)
            .Select(p => new
            {
                p.OrganizationId,
                p.ReceiptNo,
                p.Amount,
                p.Method,
                FeeMonth = p.Fee.Month,
                Net = p.Fee.Amount - p.Fee.Discount,
                Paid = p.Fee.Payments.Sum(x => x.Amount),
                StudentId = p.Fee.Enrollment.StudentId,
                StudentName = p.Fee.Enrollment.Student.Name,
                p.Fee.Enrollment.Student.GuardianPhone,
                p.Fee.Enrollment.Student.GuardianEmail
            })
            .FirstOrDefaultAsync(ct);

        if (row is null) return null;

        var institution = await InstitutionAsync(row.OrganizationId, ct);

        return new PaymentInfo(
            row.OrganizationId, institution, row.StudentId, row.StudentName,
            row.GuardianPhone, row.GuardianEmail, row.ReceiptNo, row.Amount, row.Method,
            row.FeeMonth, Math.Max(0m, row.Net - row.Paid));
    }

    private async Task<Result<ReportMessage>> BuildReportAsync(Guid studentId, CancellationToken ct)
    {
        // The portal builds the report. Tenant filter makes other institutions' students "not found".
        var report = await _portal.GetReportForStaffAsync(studentId, ct);
        if (!report.Succeeded) return Result<ReportMessage>.Failure(report.ErrorCode!, report.ErrorMessage!);

        var contact = await _db.Students.AsNoTracking()
            .Where(s => s.Id == studentId)
            .Select(s => new { s.OrganizationId, s.GuardianPhone, s.GuardianEmail, s.ParentToken })
            .FirstOrDefaultAsync(ct);

        if (contact is null) return Failures.NotFound<ReportMessage>("Student");

        var link = $"{_settings.FrontendBaseUrl.TrimEnd('/')}/parent/{contact.ParentToken}";
        var (subject, body) = MessageTemplates.Report(report.Value!, link);

        return Result<ReportMessage>.Success(
            new ReportMessage(contact.OrganizationId, contact.GuardianPhone, contact.GuardianEmail, subject, body));
    }
}