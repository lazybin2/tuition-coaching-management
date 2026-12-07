using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TuitionCoaching.API.Authorization;
using TuitionCoaching.Application.Reports;

namespace TuitionCoaching.API.Controllers;

// No class-level [Authorize]: every action has its own policy
[Route("api")]
public class ReportsController : ApiControllerBase
{
    private readonly IReportService _reports;

    public ReportsController(IReportService reports) => _reports = reports;

    // ---------- Owner / Teacher: columns ----------

    [HttpGet("batches/{batchId:guid}/report-columns")]
    [Authorize(Policy = Policies.SessionWrite)]
    public async Task<IActionResult> ListColumns(Guid batchId, CancellationToken ct)
        => ToResult(await _reports.ListColumnsAsync(batchId, ct));

    [HttpPost("batches/{batchId:guid}/report-columns")]
    [Authorize(Policy = Policies.SessionWrite)]
    public async Task<IActionResult> CreateColumn(Guid batchId, CreateColumnRequest request, CancellationToken ct)
        => ToResult(await _reports.CreateColumnAsync(batchId, request, ct));

    [HttpPut("report-columns/{id:guid}")]
    [Authorize(Policy = Policies.SessionWrite)]
    public async Task<IActionResult> UpdateColumn(Guid id, UpdateColumnRequest request, CancellationToken ct)
        => ToResult(await _reports.UpdateColumnAsync(id, request, ct));

    // ---------- Owner / Teacher: the day sheet ----------

    // ?date=YYYY-MM-DD (default today)
    [HttpGet("batches/{batchId:guid}/reports")]
    [Authorize(Policy = Policies.SessionWrite)]
    public async Task<IActionResult> Board(Guid batchId, [FromQuery] DateOnly? date, CancellationToken ct)
        => ToResult(await _reports.GetBoardAsync(batchId, date, ct));

    [HttpPost("batches/{batchId:guid}/reports")]
    [Authorize(Policy = Policies.SessionWrite)]
    public async Task<IActionResult> Save(Guid batchId, SaveReportsRequest request, CancellationToken ct)
        => ToResult(await _reports.SaveAsync(batchId, request, ct));

    // Whole batch in one tap: defaults for everyone, exceptions for a few
    [HttpPost("batches/{batchId:guid}/reports/bulk")]
    [Authorize(Policy = Policies.SessionWrite)]
    public async Task<IActionResult> Bulk(Guid batchId, BulkReportRequest request, CancellationToken ct)
        => ToResult(await _reports.BulkAsync(batchId, request, ct));

    // Whose report is still not filled? ?date=...&onlyScheduled=true
    [HttpGet("reports/unfilled")]
    [Authorize(Policy = Policies.SessionWrite)]
    public async Task<IActionResult> Unfilled(
        [FromQuery] DateOnly? date, [FromQuery] bool onlyScheduled, CancellationToken ct)
        => ToResult(await _reports.GetUnfilledAsync(date, onlyScheduled, ct));

    // One student's reports and graph data (a teacher sees only own batches)
    [HttpGet("students/{id:guid}/reports")]
    [Authorize(Policy = Policies.SessionWrite)]
    public async Task<IActionResult> StudentReports(Guid id, [FromQuery] ReportRangeQuery query, CancellationToken ct)
        => ToResult(await _reports.GetForStaffAsync(id, query, ct));

    // ---------- Student (read only) ----------

    [HttpGet("me/student/{id:guid}/reports")]
    [Authorize(Policy = Policies.StudentPortal)]
    public async Task<IActionResult> MyReports(Guid id, [FromQuery] ReportRangeQuery query, CancellationToken ct)
        => ToResult(await _reports.GetMineAsync(id, query, ct));

    // ---------- Guardian ----------

    [HttpGet("me/children/{id:guid}/reports")]
    [Authorize(Policy = Policies.GuardianPortal)]
    public async Task<IActionResult> ChildReports(Guid id, [FromQuery] ReportRangeQuery query, CancellationToken ct)
        => ToResult(await _reports.GetChildAsync(id, query, ct));

    // Only the columns the teacher opened for guardians
    [HttpPost("me/children/{id:guid}/report-values")]
    [Authorize(Policy = Policies.GuardianPortal)]
    public async Task<IActionResult> FillValues(Guid id, GuardianSaveRequest request, CancellationToken ct)
        => ToResult(await _reports.GuardianSaveAsync(id, request, ct));
}