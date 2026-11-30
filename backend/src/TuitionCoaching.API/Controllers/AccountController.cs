using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TuitionCoaching.Application.Accounts;
using TuitionCoaching.Application.Auth;
using TuitionCoaching.Application.Common.Interfaces;

namespace TuitionCoaching.API.Controllers;

[Route("api")]
[Authorize]
public class AccountController : ApiControllerBase
{
    private readonly IAccountService _account;
    private readonly IAuthService _auth;
    private readonly ICurrentUserService _currentUser;

    public AccountController(IAccountService account, IAuthService auth, ICurrentUserService currentUser)
    {
        _account = account;
        _auth = auth;
        _currentUser = currentUser;
    }

    [HttpGet("me/profile")]
    public async Task<IActionResult> GetProfile(CancellationToken ct)
        => ToResult(await _account.GetProfileAsync(ct));

    [HttpPut("me/profile")]
    public async Task<IActionResult> UpdateProfile(UpdateProfileRequest request, CancellationToken ct)
        => ToResult(await _account.UpdateProfileAsync(request, ct));

    // Student | Guardian | Teacher | CoachingOwner. Allowed once.
    [HttpPost("me/role")]
    public async Task<IActionResult> SelectRole(SelectRoleRequest request, CancellationToken ct)
        => ToResult(await _account.SelectRoleAsync(request, ct));

    [HttpGet("me/workspaces")]
    public async Task<IActionResult> ListWorkspaces(CancellationToken ct)
        => ToResult(await _account.ListWorkspacesAsync(ct));

    [HttpPost("workspaces")]
    public async Task<IActionResult> CreateWorkspace(CreateWorkspaceRequest request, CancellationToken ct)
        => ToResult(await _account.CreateWorkspaceAsync(request, ct));

    // Returns new tokens that work inside the chosen workspace
    [HttpPost("workspaces/{id:guid}/switch")]
    public async Task<IActionResult> Switch(Guid id, CancellationToken ct)
    {
        if (_currentUser.UserId is not { } userId) return Unauthorized();

        var ip = HttpContext.Connection.RemoteIpAddress?.ToString();
        return ToResult(await _auth.SwitchWorkspaceAsync(userId, id, ip, ct));
    }
}