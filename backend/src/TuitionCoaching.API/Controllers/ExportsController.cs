using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using TuitionCoaching.API.Authorization;
using TuitionCoaching.Application.Common;
using TuitionCoaching.Application.Operations;

namespace TuitionCoaching.API.Controllers;

// Downloads. Students: Owner and Staff. Fees and payments: Owner and Accountant.
[Route("api/exports")]
public class ExportsController : ApiControllerBase
{
    private readonly IExportService _exports;

    public ExportsController(IExportService exports) => _exports = exports;

    [HttpGet("students.xlsx")]
    [Authorize(Policy = Policies.StudentWrite)]
    [EnableRateLimiting("public")]
    public async Task<IActionResult> Students(CancellationToken ct)
        => Download(await _exports.StudentsExcelAsync(ct));

    // ?month=2026-12-01 (default: this month)
    [HttpGet("fees.xlsx")]
    [Authorize(Policy = Policies.FeeManage)]
    [EnableRateLimiting("public")]
    public async Task<IActionResult> FeesExcel([FromQuery] DateOnly? month, CancellationToken ct)
        => Download(await _exports.FeesExcelAsync(month, ct));

    // ?month=...&onlyDue=true  (only the unpaid part)
    [HttpGet("fees.pdf")]
    [Authorize(Policy = Policies.FeeManage)]
    [EnableRateLimiting("public")]
    public async Task<IActionResult> FeesPdf(
        [FromQuery] DateOnly? month, [FromQuery] bool onlyDue, CancellationToken ct)
        => Download(await _exports.FeesPdfAsync(month, onlyDue, ct));

    [HttpGet("payments.xlsx")]
    [Authorize(Policy = Policies.FeeManage)]
    [EnableRateLimiting("public")]
    public async Task<IActionResult> PaymentsExcel([FromQuery] DateOnly? month, CancellationToken ct)
        => Download(await _exports.PaymentsExcelAsync(month, ct));

    private IActionResult Download(Result<ExportFile> result)
        => result.Succeeded
            ? File(result.Value!.Content, result.Value.ContentType, result.Value.FileName)
            : ToResult(result);
}