using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TuitionCoaching.API.Authorization;
using TuitionCoaching.Application.Exams;

namespace TuitionCoaching.API.Controllers;

[Route("api")]
public class ExamsController : ApiControllerBase
{
    private readonly IExamService _exams;

    public ExamsController(IExamService exams) => _exams = exams;

    // ---------- Owner and teacher ----------

    [HttpGet("batches/{batchId:guid}/exams")]
    [Authorize(Policy = Policies.SessionWrite)]
    public async Task<IActionResult> List(Guid batchId, [FromQuery] ExamListQuery query, CancellationToken ct)
        => ToResult(await _exams.ListByBatchAsync(batchId, query, ct));

    [HttpPost("batches/{batchId:guid}/exams")]
    [Authorize(Policy = Policies.SessionWrite)]
    public async Task<IActionResult> Create(Guid batchId, CreateExamRequest request, CancellationToken ct)
        => ToResult(await _exams.CreateAsync(batchId, request, ct));

    // Merit list
    [HttpGet("exams/{id:guid}/results")]
    [Authorize(Policy = Policies.SessionWrite)]
    public async Task<IActionResult> Results(Guid id, CancellationToken ct)
        => ToResult(await _exams.GetResultsAsync(id, ct));

    [HttpPost("exams/{id:guid}/results")]
    [Authorize(Policy = Policies.SessionWrite)]
    public async Task<IActionResult> EnterResults(Guid id, EnterResultsRequest request, CancellationToken ct)
        => ToResult(await _exams.EnterResultsAsync(id, request, ct));

    // ---------- One student's progress graph and weak topics ----------

    [HttpGet("students/{id:guid}/exams")]
    [Authorize(Policy = Policies.StudentRead)]
    public async Task<IActionResult> StudentProgress(Guid id, CancellationToken ct)
        => ToResult(await _exams.GetStudentProgressAsync(id, ct));

    // ---------- Student and guardian portals (read only) ----------

    [HttpGet("me/student/{id:guid}/exams")]
    [Authorize(Policy = Policies.StudentPortal)]
    public async Task<IActionResult> MyProgress(Guid id, CancellationToken ct)
        => ToResult(await _exams.GetMyProgressAsync(id, ct));

    [HttpGet("me/children/{id:guid}/exams")]
    [Authorize(Policy = Policies.GuardianPortal)]
    public async Task<IActionResult> ChildProgress(Guid id, CancellationToken ct)
        => ToResult(await _exams.GetChildProgressAsync(id, ct));
}