using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TuitionCoaching.API.Authorization;
using TuitionCoaching.Application.Announcements;

namespace TuitionCoaching.API.Controllers;

// No class-level [Authorize]: every action has its own policy
[Route("api")]
public class AnnouncementsController : ApiControllerBase
{
    private readonly IAnnouncementService _announcements;
    private readonly IPlatformAnnouncementService _platform;
    private readonly INotificationPreferenceService _preferences;

    public AnnouncementsController(
        IAnnouncementService announcements,
        IPlatformAnnouncementService platform,
        INotificationPreferenceService preferences)
    {
        _announcements = announcements;
        _platform = platform;
        _preferences = preferences;
    }

    // ---------- Owner / Teacher: announcements to their own students and guardians ----------

    // How many people would receive it (nothing is sent)
    [HttpPost("announcements/preview")]
    [Authorize(Policy = Policies.SessionWrite)]
    public async Task<IActionResult> Preview(SendAnnouncementRequest request, CancellationToken ct)
        => ToResult(await _announcements.PreviewAsync(request, ct));

    [HttpPost("announcements")]
    [Authorize(Policy = Policies.SessionWrite)]
    public async Task<IActionResult> Send(SendAnnouncementRequest request, CancellationToken ct)
        => ToResult(await _announcements.SendAsync(request, ct));

    [HttpGet("announcements")]
    [Authorize(Policy = Policies.SessionWrite)]
    public async Task<IActionResult> List([FromQuery] AnnouncementListQuery query, CancellationToken ct)
        => ToResult(await _announcements.ListAsync(query, ct));

    [HttpGet("announcements/{id:guid}")]
    [Authorize(Policy = Policies.SessionWrite)]
    public async Task<IActionResult> Get(Guid id, CancellationToken ct)
        => ToResult(await _announcements.GetAsync(id, ct));

    // ---------- Platform Admin ----------

    [HttpPost("admin/announcements")]
    [Authorize(Policy = Policies.PlatformAdmin)]
    public async Task<IActionResult> SendPlatform(PlatformAnnouncementRequest request, CancellationToken ct)
        => ToResult(await _platform.SendAsync(request, ct));

    [HttpGet("admin/announcements")]
    [Authorize(Policy = Policies.PlatformAdmin)]
    public async Task<IActionResult> ListPlatform([FromQuery] AnnouncementListQuery query, CancellationToken ct)
        => ToResult(await _platform.ListAsync(query, ct));

    // Shows the progress: status Pending while it is still being delivered, then Done
    [HttpGet("admin/announcements/{id:guid}")]
    [Authorize(Policy = Policies.PlatformAdmin)]
    public async Task<IActionResult> GetPlatform(Guid id, CancellationToken ct)
        => ToResult(await _platform.GetAsync(id, ct));

    [HttpPost("admin/announcements/{id:guid}/stop")]
    [Authorize(Policy = Policies.PlatformAdmin)]
    public async Task<IActionResult> StopPlatform(Guid id, CancellationToken ct)
        => ToResult(await _platform.StopAsync(id, ct));

    // ---------- Every logged-in person: own notification preferences ----------

    [HttpGet("me/notification-preferences")]
    [Authorize]
    public async Task<IActionResult> GetPreferences(CancellationToken ct)
        => ToResult(await _preferences.GetAsync(ct));

    [HttpPut("me/notification-preferences")]
    [Authorize]
    public async Task<IActionResult> UpdatePreferences(UpdatePreferencesRequest request, CancellationToken ct)
        => ToResult(await _preferences.UpdateAsync(request, ct));
}