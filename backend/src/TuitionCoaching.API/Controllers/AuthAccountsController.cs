using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using TuitionCoaching.Application.Auth;
using TuitionCoaching.Application.Common.Interfaces;

namespace TuitionCoaching.API.Controllers;

[Route("api/auth")]
public class AuthAccountsController : ApiControllerBase
{
    private readonly IAuthService _auth;
    private readonly ICurrentUserService _currentUser;

    public AuthAccountsController(IAuthService auth, ICurrentUserService currentUser)
    {
        _auth = auth;
        _currentUser = currentUser;
    }

    // When login returns "multiple_accounts", call this to list the institutions to choose from
    [HttpPost("accounts")]
    [AllowAnonymous]
    [EnableRateLimiting("auth")]
    public async Task<IActionResult> Accounts(LoginRequest request, CancellationToken ct)
        => ToResult(await _auth.ListAccountsAsync(request, ct));

    // Any logged-in user links Google / Microsoft / Apple. provider: google | microsoft | apple
    [HttpPost("link/{provider}")]
    [Authorize]
    [EnableRateLimiting("auth")]
    public async Task<IActionResult> Link(string provider, LinkExternalRequest request, CancellationToken ct)
    {
        if (_currentUser.UserId is not { } userId) return Unauthorized();
        return ToResult(await _auth.LinkExternalAsync(userId, provider, request.IdToken, ct));
    }
}