using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TuitionCoaching.API.Authorization;
using TuitionCoaching.Application.Cycles;

namespace TuitionCoaching.API.Controllers;

// Tuition mode only, run by the teacher (Owner)
[Route("api")]
[Authorize(Policy = Policies.TuitionOwner)]
public class CyclesController : ApiControllerBase
{
    private readonly ICycleService _cycles;

    public CyclesController(ICycleService cycles) => _cycles = cycles;

    // ---------- Plans ----------

    // The teacher's "today" screen: every plan with its running cycle and remaining days
    [HttpGet("tuition/plans")]
    public async Task<IActionResult> List([FromQuery] PlanListQuery query, CancellationToken ct)
        => ToResult(await _cycles.ListAsync(query, ct));

    [HttpGet("enrollments/{id:guid}/plan")]
    public async Task<IActionResult> GetByEnrollment(Guid id, CancellationToken ct)
        => ToResult(await _cycles.GetByEnrollmentAsync(id, ct));

    [HttpPost("enrollments/{id:guid}/plan")]
    public async Task<IActionResult> Create(Guid id, UpsertPlanRequest request, CancellationToken ct)
        => ToResult(await _cycles.CreateAsync(id, request, ct));

    // Optional ?cycleId= shows the days of an older cycle
    [HttpGet("plans/{id:guid}")]
    public async Task<IActionResult> Get(Guid id, [FromQuery] Guid? cycleId, CancellationToken ct)
        => ToResult(await _cycles.GetAsync(id, cycleId, ct));

    [HttpPut("plans/{id:guid}")]
    public async Task<IActionResult> Update(Guid id, UpsertPlanRequest request, CancellationToken ct)
        => ToResult(await _cycles.UpdateAsync(id, request, ct));

    [HttpPost("plans/{id:guid}/activate")]
    public async Task<IActionResult> Activate(Guid id, CancellationToken ct)
        => ToResult(await _cycles.SetActiveAsync(id, true, ct));

    [HttpPost("plans/{id:guid}/deactivate")]
    public async Task<IActionResult> Deactivate(Guid id, CancellationToken ct)
        => ToResult(await _cycles.SetActiveAsync(id, false, ct));

    // ---------- Days ----------

    // One student, one day (Taught, Makeup, StudentAbsent, TeacherOff, Holiday)
    [HttpPost("plans/{id:guid}/days")]
    public async Task<IActionResult> RecordDay(Guid id, RecordDayRequest request, CancellationToken ct)
        => ToResult(await _cycles.RecordDayAsync(id, request, ct));

    // Undo a mistake
    [HttpDelete("plan-days/{id:guid}")]
    public async Task<IActionResult> DeleteDay(Guid id, CancellationToken ct)
        => ToResult(await _cycles.DeleteDayAsync(id, ct));

    // Whole batch in one tap: everyone Taught, except the listed exceptions
    [HttpPost("batches/{batchId:guid}/plan-days/bulk")]
    public async Task<IActionResult> Bulk(Guid batchId, BulkDayRequest request, CancellationToken ct)
        => ToResult(await _cycles.RecordBulkAsync(batchId, request, ct));
}