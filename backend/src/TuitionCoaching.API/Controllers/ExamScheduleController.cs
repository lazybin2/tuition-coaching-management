using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TuitionCoaching.API.Authorization;
using TuitionCoaching.Application.Exams;

namespace TuitionCoaching.API.Controllers;

// No class-level [Authorize]: every action has its own policy
[Route("api")]
public class ExamScheduleController : ApiControllerBase
{
    private readonly IExamScheduleService _schedule;

    public ExamScheduleController(IExamScheduleService schedule) => _schedule = schedule;

    // ---------- Owner / Teacher ----------

    // Creates an exam with a date, a time, a duration and the topics
    [HttpPost("batches/{batchId:guid}/exams/scheduled")]
    [Authorize(Policy = Policies.SessionWrite)]
    public async Task<IActionResult> Create(Guid batchId, ScheduleExamRequest request, CancellationToken ct)
        => ToResult(await _schedule.CreateAsync(batchId, request, ct));

    // Change the time or the topics (also adds a schedule to an old exam)
    [HttpPut("exams/{id:guid}/schedule")]
    [Authorize(Policy = Policies.SessionWrite)]
    public async Task<IActionResult> Update(Guid id, UpdateExamScheduleRequest request, CancellationToken ct)
        => ToResult(await _schedule.UpdateAsync(id, request, ct));

    [HttpPost("exams/{id:guid}/cancel")]
    [Authorize(Policy = Policies.SessionWrite)]
    public async Task<IActionResult> Cancel(Guid id, CancelExamRequest request, CancellationToken ct)
        => ToResult(await _schedule.CancelAsync(id, request, ct));

    [HttpGet("exams/{id:guid}/schedule")]
    [Authorize(Policy = Policies.SessionWrite)]
    public async Task<IActionResult> Get(Guid id, CancellationToken ct)
        => ToResult(await _schedule.GetAsync(id, ct));

    // ?from=&to=&batchId=&includeCancelled=  (default: today to 60 days later)
    [HttpGet("exam-schedule")]
    [Authorize(Policy = Policies.SessionWrite)]
    public async Task<IActionResult> List([FromQuery] ExamCalendarQuery query, CancellationToken ct)
        => ToResult(await _schedule.ListAsync(query, ct));

    // ---------- Student (read only) ----------

    [HttpGet("me/student/exam-schedule")]
    [Authorize(Policy = Policies.StudentPortal)]
    public async Task<IActionResult> MyExams(CancellationToken ct)
        => ToResult(await _schedule.GetStudentCalendarAsync(ct));

    // ---------- Guardian (read only) ----------

    // All children, or one child with ?studentId=
    [HttpGet("me/children/exam-schedule")]
    [Authorize(Policy = Policies.GuardianPortal)]
    public async Task<IActionResult> ChildrenExams([FromQuery] Guid? studentId, CancellationToken ct)
        => ToResult(await _schedule.GetGuardianCalendarAsync(studentId, ct));
}