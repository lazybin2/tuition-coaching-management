using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TuitionCoaching.API.Authorization;
using TuitionCoaching.Application.Batches;

namespace TuitionCoaching.API.Controllers;

[Route("api/batches")]
[Authorize]
public class BatchesController : ApiControllerBase
{
    private readonly IBatchService _batches;

    public BatchesController(IBatchService batches) => _batches = batches;

    [HttpGet]
    [Authorize(Policy = Policies.BatchRead)]
    public async Task<IActionResult> List([FromQuery] BatchListQuery query, CancellationToken ct)
        => ToResult(await _batches.ListAsync(query, ct));

    [HttpGet("{id:guid}")]
    [Authorize(Policy = Policies.BatchRead)]
    public async Task<IActionResult> Get(Guid id, CancellationToken ct)
        => ToResult(await _batches.GetAsync(id, ct));

    [HttpPost]
    [Authorize(Policy = Policies.BatchWrite)]
    public async Task<IActionResult> Create(BatchRequest request, CancellationToken ct)
        => ToResult(await _batches.CreateAsync(request, ct));

    [HttpPut("{id:guid}")]
    [Authorize(Policy = Policies.BatchWrite)]
    public async Task<IActionResult> Update(Guid id, BatchRequest request, CancellationToken ct)
        => ToResult(await _batches.UpdateAsync(id, request, ct));

    [HttpDelete("{id:guid}")]
    [Authorize(Policy = Policies.BatchWrite)]
    public async Task<IActionResult> Deactivate(Guid id, CancellationToken ct)
        => ToResult(await _batches.SetActiveAsync(id, false, ct));

    [HttpPost("{id:guid}/activate")]
    [Authorize(Policy = Policies.BatchWrite)]
    public async Task<IActionResult> Activate(Guid id, CancellationToken ct)
        => ToResult(await _batches.SetActiveAsync(id, true, ct));
}