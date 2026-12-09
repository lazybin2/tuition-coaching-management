using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TuitionCoaching.API.Authorization;
using TuitionCoaching.Application.Operations;

namespace TuitionCoaching.API.Controllers;

// No class-level [Authorize]: every action has its own policy
[Route("api")]
public class OperationsController : ApiControllerBase
{
    private readonly IHolidayService _holidays;
    private readonly ICleanupService _cleanup;

    public OperationsController(IHolidayService holidays, ICleanupService cleanup)
    {
        _holidays = holidays;
        _cleanup = cleanup;
    }

    // ---------- Holidays and cancelled classes (Owner and Teacher) ----------

    [HttpPost("holidays")]
    [Authorize(Policy = Policies.SessionWrite)]
    public async Task<IActionResult> Create(CreateHolidayRequest request, CancellationToken ct)
        => ToResult(await _holidays.CreateAsync(request, ct));

    // ?from=&to=&batchId=  (default: today to 90 days later)
    [HttpGet("holidays")]
    [Authorize(Policy = Policies.SessionWrite)]
    public async Task<IActionResult> List([FromQuery] HolidayListQuery query, CancellationToken ct)
        => ToResult(await _holidays.ListAsync(query, ct));

    [HttpDelete("holidays/{id:guid}")]
    [Authorize(Policy = Policies.SessionWrite)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
        => ToResult(await _holidays.DeleteAsync(id, ct));

    // ---------- Platform Admin: run the cleanup right now ----------

    [HttpPost("admin/cleanup/run")]
    [Authorize(Policy = Policies.PlatformAdmin)]
    public async Task<IActionResult> RunCleanup(CancellationToken ct)
        => Ok(await _cleanup.RunAsync(ct));
}