using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TuitionCoaching.API.Authorization;
using TuitionCoaching.Application.Insights;

namespace TuitionCoaching.API.Controllers;

[Route("api/insights")]
[Authorize(Policy = Policies.AlertRead)]
public class InsightsController : ApiControllerBase
{
    private readonly IInsightService _insights;

    public InsightsController(IInsightService insights) => _insights = insights;

    // ?minLevel=Low | Medium | High (default Medium)
    [HttpGet("dropout-risk")]
    public async Task<IActionResult> DropoutRisk(
        [FromQuery] RiskLevel minLevel = RiskLevel.Medium, CancellationToken ct = default)
        => ToResult(await _insights.GetDropoutRiskAsync(minLevel, ct));
}