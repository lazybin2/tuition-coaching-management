using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TuitionCoaching.API.Authorization;
using TuitionCoaching.Application.Dashboard;

namespace TuitionCoaching.API.Controllers;

[Route("api/dashboard")]
[Authorize(Policy = Policies.DashboardRead)]
public class DashboardController : ApiControllerBase
{
    private readonly IDashboardService _dashboard;

    public DashboardController(IDashboardService dashboard) => _dashboard = dashboard;

    // Optional ?month=2026-11-01 (default: current month)
    [HttpGet]
    public async Task<IActionResult> Get([FromQuery] DateOnly? month, CancellationToken ct)
        => ToResult(await _dashboard.GetAsync(month, ct));
}