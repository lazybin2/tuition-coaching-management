using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TuitionCoaching.API.Authorization;
using TuitionCoaching.Application.Fees;

namespace TuitionCoaching.API.Controllers;

[Route("api/fees")]
[Authorize(Policy = Policies.FeeManage)]
public class FeesController : ApiControllerBase
{
    private readonly IFeeService _fees;

    public FeesController(IFeeService fees) => _fees = fees;

    [HttpGet]
    public async Task<IActionResult> List([FromQuery] FeeListQuery query, CancellationToken ct)
        => ToResult(await _fees.ListAsync(query, ct));

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Get(Guid id, CancellationToken ct)
        => ToResult(await _fees.GetAsync(id, ct));

    // Creates the fee of every eligible enrollment for one month in a single action
    [HttpPost("generate")]
    public async Task<IActionResult> Generate(GenerateFeesRequest request, CancellationToken ct)
        => ToResult(await _fees.GenerateAsync(request, ct));
}