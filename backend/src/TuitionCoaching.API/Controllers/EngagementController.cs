using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TuitionCoaching.API.Authorization;
using TuitionCoaching.Application.Engagement;

namespace TuitionCoaching.API.Controllers;

[Route("api")]
public class EngagementController : ApiControllerBase
{
    private readonly IInboxService _inbox;
    private readonly IReminderService _reminders;
    private readonly IReportDigestService _digest;
    private readonly ISchedulerService _scheduler;

    public EngagementController(
        IInboxService inbox, IReminderService reminders, IReportDigestService digest, ISchedulerService scheduler)
    {
        _inbox = inbox;
        _reminders = reminders;
        _digest = digest;
        _scheduler = scheduler;
    }

    // ---------- Inbox (every logged-in person, own messages only) ----------

    [HttpGet("me/inbox")]
    [Authorize]
    public async Task<IActionResult> Inbox([FromQuery] InboxQuery query, CancellationToken ct)
        => ToResult(await _inbox.ListAsync(query, ct));

    [HttpGet("me/inbox/unread-count")]
    [Authorize]
    public async Task<IActionResult> UnreadCount(CancellationToken ct)
        => ToResult(await _inbox.UnreadCountAsync(ct));

    [HttpPost("me/inbox/{id:guid}/read")]
    [Authorize]
    public async Task<IActionResult> MarkRead(Guid id, CancellationToken ct)
        => ToResult(await _inbox.MarkReadAsync(id, ct));

    [HttpPost("me/inbox/read-all")]
    [Authorize]
    public async Task<IActionResult> MarkAllRead(CancellationToken ct)
        => ToResult(await _inbox.MarkAllReadAsync(ct));

    // Sends a test message to myself (inbox and phone push)
    [HttpPost("me/notifications/test")]
    [Authorize]
    public async Task<IActionResult> SendTest(CancellationToken ct)
        => ToResult(await _inbox.SendTestAsync(ct));

    // ---------- Phone devices ----------

    [HttpGet("me/devices")]
    [Authorize]
    public async Task<IActionResult> Devices(CancellationToken ct)
        => ToResult(await _inbox.ListDevicesAsync(ct));

    [HttpPost("me/devices")]
    [Authorize]
    public async Task<IActionResult> RegisterDevice(RegisterDeviceRequest request, CancellationToken ct)
        => ToResult(await _inbox.RegisterDeviceAsync(request, ct));

    [HttpDelete("me/devices/{id:guid}")]
    [Authorize]
    public async Task<IActionResult> RemoveDevice(Guid id, CancellationToken ct)
        => ToResult(await _inbox.RemoveDeviceAsync(id, ct));

    // ---------- Built-in reminders (Owner / Teacher) ----------

    [HttpGet("me/reminder-settings")]
    [Authorize(Policy = Policies.SessionWrite)]
    public async Task<IActionResult> GetSettings(CancellationToken ct)
        => ToResult(await _reminders.GetSettingsAsync(ct));

    [HttpPut("me/reminder-settings")]
    [Authorize(Policy = Policies.SessionWrite)]
    public async Task<IActionResult> UpdateSettings(UpdateReminderSettingsRequest request, CancellationToken ct)
        => ToResult(await _reminders.UpdateSettingsAsync(request, ct));

    // ---------- Custom reminders (every logged-in person) ----------

    [HttpGet("me/reminders")]
    [Authorize]
    public async Task<IActionResult> ListReminders(CancellationToken ct)
        => ToResult(await _reminders.ListCustomAsync(ct));

    [HttpPost("me/reminders")]
    [Authorize]
    public async Task<IActionResult> CreateReminder(CustomReminderRequest request, CancellationToken ct)
        => ToResult(await _reminders.CreateCustomAsync(request, ct));

    [HttpPut("me/reminders/{id:guid}")]
    [Authorize]
    public async Task<IActionResult> UpdateReminder(Guid id, CustomReminderRequest request, CancellationToken ct)
        => ToResult(await _reminders.UpdateCustomAsync(id, request, ct));

    [HttpDelete("me/reminders/{id:guid}")]
    [Authorize]
    public async Task<IActionResult> DeleteReminder(Guid id, CancellationToken ct)
        => ToResult(await _reminders.DeleteCustomAsync(id, ct));

    // ---------- Report schedule (Owner / Teacher) ----------

    [HttpGet("batches/{batchId:guid}/report-schedule")]
    [Authorize(Policy = Policies.SessionWrite)]
    public async Task<IActionResult> GetSchedule(Guid batchId, CancellationToken ct)
        => ToResult(await _digest.GetScheduleAsync(batchId, ct));

    [HttpPut("batches/{batchId:guid}/report-schedule")]
    [Authorize(Policy = Policies.SessionWrite)]
    public async Task<IActionResult> SaveSchedule(Guid batchId, ReportScheduleRequest request, CancellationToken ct)
        => ToResult(await _digest.SaveScheduleAsync(batchId, request, ct));

    // Send the report now (whole batch, or the listed students)
    [HttpPost("batches/{batchId:guid}/report-digest/send")]
    [Authorize(Policy = Policies.SessionWrite)]
    public async Task<IActionResult> SendDigest(Guid batchId, SendDigestRequest request, CancellationToken ct)
        => ToResult(await _digest.SendAsync(batchId, request, ct));

    // ---------- Platform Admin: run the background tasks right now ----------

    [HttpPost("admin/scheduler/run")]
    [Authorize(Policy = Policies.PlatformAdmin)]
    public async Task<IActionResult> RunScheduler(CancellationToken ct)
        => Ok(await _scheduler.RunAllAsync(ct));
}