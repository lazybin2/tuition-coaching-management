using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TuitionCoaching.API.Authorization;
using TuitionCoaching.Application.Alerts;

namespace TuitionCoaching.API.Controllers;

[Route("api/alerts")]
[Authorize(Policy = Policies.AlertRead)]
public class AlertsController : ApiControllerBase
{
    private readonly IAlertService _alerts;

    public AlertsController(IAlertService alerts) => _alerts = alerts;

    // Students absent in their last N classes in a row (default 3)
    [HttpGet("absent")]
    public async Task<IActionResult> Absent([FromQuery] int threshold = 3, CancellationToken ct = default)
        => ToResult(await _alerts.GetAbsenceAlertsAsync(threshold, ct));
}