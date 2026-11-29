using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TuitionCoaching.API.Authorization;
using TuitionCoaching.Application.Notifications;

namespace TuitionCoaching.API.Controllers;

[Route("api")]
[Authorize]
public class NotificationsController : ApiControllerBase
{
    private readonly INotificationService _notifications;

    public NotificationsController(INotificationService notifications) => _notifications = notifications;

    // ---------- WhatsApp: open the returned "url" in a browser, then press Send ----------

    [HttpGet("payments/{id:guid}/whatsapp")]
    [Authorize(Policy = Policies.FeeManage)]
    public async Task<IActionResult> PaymentWhatsApp(Guid id, CancellationToken ct)
        => ToResult(await _notifications.GetPaymentWhatsAppAsync(id, ct));

    [HttpGet("fees/{id:guid}/whatsapp-reminder")]
    [Authorize(Policy = Policies.FeeManage)]
    public async Task<IActionResult> DueReminder(Guid id, CancellationToken ct)
        => ToResult(await _notifications.GetDueReminderWhatsAppAsync(id, ct));

    [HttpGet("students/{id:guid}/report/whatsapp")]
    [Authorize(Policy = Policies.StudentWrite)]
    public async Task<IActionResult> ReportWhatsApp(Guid id, CancellationToken ct)
        => ToResult(await _notifications.GetReportWhatsAppAsync(id, ct));

    // ---------- Email ----------

    [HttpPost("students/{id:guid}/report/email")]
    [Authorize(Policy = Policies.StudentWrite)]
    public async Task<IActionResult> ReportEmail(Guid id, CancellationToken ct)
        => ToResult(await _notifications.QueueReportEmailAsync(id, ct));

    // ---------- History (Owner) ----------

    [HttpGet("notifications")]
    [Authorize(Policy = Policies.DashboardRead)]
    public async Task<IActionResult> List([FromQuery] NotificationListQuery query, CancellationToken ct)
        => ToResult(await _notifications.ListAsync(query, ct));
}