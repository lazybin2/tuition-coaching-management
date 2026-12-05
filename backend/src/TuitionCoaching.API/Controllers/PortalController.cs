using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using TuitionCoaching.API.Authorization;
using TuitionCoaching.Application.Portal;

namespace TuitionCoaching.API.Controllers;

[Route("api")]
public class PortalController : ApiControllerBase
{
    private readonly IPortalService _portal;

    public PortalController(IPortalService portal) => _portal = portal;

    // ---------- Student (read only) ----------

    // Student records connected to my account
    [HttpGet("me/student")]
    [Authorize(Policy = Policies.StudentPortal)]
    public async Task<IActionResult> MyRecords(CancellationToken ct)
        => ToResult(await _portal.ListMyRecordsAsync(ct));

    [HttpGet("me/student/{id:guid}/report")]
    [Authorize(Policy = Policies.StudentPortal)]
    public async Task<IActionResult> MyReport(Guid id, CancellationToken ct)
        => ToResult(await _portal.GetMyReportAsync(id, ct));

    // ---------- Guardian (read only) ----------

    [HttpGet("me/children")]
    [Authorize(Policy = Policies.GuardianPortal)]
    public async Task<IActionResult> Children(CancellationToken ct)
        => ToResult(await _portal.ListChildrenAsync(ct));

    [HttpGet("me/children/{id:guid}/report")]
    [Authorize(Policy = Policies.GuardianPortal)]
    public async Task<IActionResult> ChildReport(Guid id, CancellationToken ct)
        => ToResult(await _portal.GetChildReportAsync(id, ct));

    // ---------- Public private link ----------

    [HttpGet("parent/{token}/report")]
    [AllowAnonymous]
    [EnableRateLimiting("public")]
    public async Task<IActionResult> ByToken(string token, CancellationToken ct)
        => ToResult(await _portal.GetReportByTokenAsync(token, ct));
}