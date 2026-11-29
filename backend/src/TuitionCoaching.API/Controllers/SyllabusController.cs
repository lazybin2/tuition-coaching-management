using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TuitionCoaching.API.Authorization;
using TuitionCoaching.Application.Syllabus;

namespace TuitionCoaching.API.Controllers;

// Owner and the batch teacher
[Route("api")]
[Authorize(Policy = Policies.SessionWrite)]
public class SyllabusController : ApiControllerBase
{
    private readonly ISyllabusService _syllabus;

    public SyllabusController(ISyllabusService syllabus) => _syllabus = syllabus;

    // Chapters, topics and the progress bar numbers of one batch
    [HttpGet("batches/{batchId:guid}/syllabus")]
    public async Task<IActionResult> Get(Guid batchId, CancellationToken ct)
        => ToResult(await _syllabus.GetAsync(batchId, ct));

    [HttpPost("batches/{batchId:guid}/syllabus")]
    public async Task<IActionResult> Add(Guid batchId, AddSyllabusRequest request, CancellationToken ct)
        => ToResult(await _syllabus.AddAsync(batchId, request, ct));

    [HttpPut("syllabus/{id:guid}")]
    public async Task<IActionResult> Update(Guid id, UpdateSyllabusTopicRequest request, CancellationToken ct)
        => ToResult(await _syllabus.UpdateAsync(id, request, ct));

    [HttpPost("syllabus/{id:guid}/done")]
    public async Task<IActionResult> SetDone(Guid id, SetDoneRequest request, CancellationToken ct)
        => ToResult(await _syllabus.SetDoneAsync(id, request, ct));

    [HttpDelete("syllabus/{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
        => ToResult(await _syllabus.DeleteAsync(id, ct));
}