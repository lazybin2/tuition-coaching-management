using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TuitionCoaching.API.Authorization;
using TuitionCoaching.Application.Users;

namespace TuitionCoaching.API.Controllers;

// Coaching mode only, Owner only
[Route("api/users")]
[Authorize(Policy = Policies.CoachingOwner)]
public class UsersController : ApiControllerBase
{
    private readonly IUserService _users;

    public UsersController(IUserService users) => _users = users;

    [HttpGet]
    public async Task<IActionResult> List([FromQuery] UserListQuery query, CancellationToken ct)
        => ToResult(await _users.ListAsync(query, ct));

    [HttpPost]
    public async Task<IActionResult> Create(CreateUserRequest request, CancellationToken ct)
        => ToResult(await _users.CreateAsync(request, ct));

    [HttpPut("{id:guid}")]
    public async Task<IActionResult> Update(Guid id, UpdateUserRequest request, CancellationToken ct)
        => ToResult(await _users.UpdateAsync(id, request, ct));

    [HttpPost("{id:guid}/reset-password")]
    public async Task<IActionResult> ResetPassword(Guid id, CancellationToken ct)
        => ToResult(await _users.ResetPasswordAsync(id, ct));
}