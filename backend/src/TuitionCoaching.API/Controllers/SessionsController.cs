using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TuitionCoaching.API.Authorization;
using TuitionCoaching.Application.Attendance;
using TuitionCoaching.Application.Sessions;

namespace TuitionCoaching.API.Controllers;

[Route("api")]
[Authorize(Policy = Policies.SessionWrite)]
public class SessionsController : ApiControllerBase
{
    private readonly ISessionService _sessions;
    private readonly IAttendanceService _attendance;

    public SessionsController(ISessionService sessions, IAttendanceService attendance)
    {
        _sessions = sessions;
        _attendance = attendance;
    }

    //Class log

    [HttpGet("batches/{batchId:guid}/sessions")]
    public async Task<IActionResult> ListByBatch(
        Guid batchId, [FromQuery] SessionListQuery query, CancellationToken ct)
        => ToResult(await _sessions.ListByBatchAsync(batchId, query, ct));

    [HttpPost("batches/{batchId:guid}/sessions")]
    public async Task<IActionResult> Create(Guid batchId, SessionRequest request, CancellationToken ct)
        => ToResult(await _sessions.CreateAsync(batchId, request, ct));

    [HttpGet("sessions/{id:guid}")]
    public async Task<IActionResult> Get(Guid id, CancellationToken ct)
        => ToResult(await _sessions.GetAsync(id, ct));

    [HttpPut("sessions/{id:guid}")]
    public async Task<IActionResult> Update(Guid id, SessionRequest request, CancellationToken ct)
        => ToResult(await _sessions.UpdateAsync(id, request, ct));

    //Attendance

    [HttpGet("sessions/{id:guid}/attendance")]
    public async Task<IActionResult> GetAttendance(Guid id, CancellationToken ct)
        => ToResult(await _attendance.GetSheetAsync(id, ct));

    [HttpPost("sessions/{id:guid}/attendance")]
    public async Task<IActionResult> MarkAttendance(Guid id, MarkAttendanceRequest request, CancellationToken ct)
        => ToResult(await _attendance.MarkAsync(id, request, ct));
}