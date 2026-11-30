using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using TuitionCoaching.API.Authorization;
using TuitionCoaching.Application.Members;

namespace TuitionCoaching.API.Controllers;

// Coaching mode only, Owner only
[Route("api/members")]
[Authorize(Policy = Policies.CoachingOwner)]
public class MembersController : ApiControllerBase
{
    private readonly IMemberService _members;

    public MembersController(IMemberService members) => _members = members;

    [HttpGet]
    public async Task<IActionResult> List([FromQuery] MemberListQuery query, CancellationToken ct)
        => ToResult(await _members.ListAsync(query, ct));

    // Exact email only
    [HttpGet("search")]
    [EnableRateLimiting("public")]
    public async Task<IActionResult> Search([FromQuery] string? email, CancellationToken ct)
        => ToResult(await _members.SearchAsync(email ?? string.Empty, ct));

    [HttpPost]
    public async Task<IActionResult> Add(AddMemberRequest request, CancellationToken ct)
        => ToResult(await _members.AddAsync(request, ct));

    [HttpPut("{id:guid}")]
    public async Task<IActionResult> Update(Guid id, UpdateMemberRequest request, CancellationToken ct)
        => ToResult(await _members.UpdateAsync(id, request, ct));
}