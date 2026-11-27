using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TuitionCoaching.API.Authorization;
using TuitionCoaching.Application.Enrollments;

namespace TuitionCoaching.API.Controllers;

[Route("api")]
[Authorize]
public class EnrollmentsController : ApiControllerBase
{
    private readonly IEnrollmentService _enrollments;

    public EnrollmentsController(IEnrollmentService enrollments) => _enrollments = enrollments;

    [HttpPost("enrollments")]
    [Authorize(Policy = Policies.EnrollmentWrite)]
    public async Task<IActionResult> Enroll(EnrollRequest request, CancellationToken ct)
        => ToResult(await _enrollments.EnrollAsync(request, ct));

    [HttpPut("enrollments/{id:guid}")]
    [Authorize(Policy = Policies.EnrollmentWrite)]
    public async Task<IActionResult> Update(Guid id, UpdateEnrollmentRequest request, CancellationToken ct)
        => ToResult(await _enrollments.UpdateAsync(id, request, ct));

    [HttpDelete("enrollments/{id:guid}")]
    [Authorize(Policy = Policies.EnrollmentWrite)]
    public async Task<IActionResult> Deactivate(Guid id, CancellationToken ct)
        => ToResult(await _enrollments.DeactivateAsync(id, ct));

    [HttpGet("batches/{batchId:guid}/enrollments")]
    [Authorize(Policy = Policies.EnrollmentRead)]
    public async Task<IActionResult> ListByBatch(
        Guid batchId, [FromQuery] EnrollmentListQuery query, CancellationToken ct)
        => ToResult(await _enrollments.ListByBatchAsync(batchId, query, ct));
}