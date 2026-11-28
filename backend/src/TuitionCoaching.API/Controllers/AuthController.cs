using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using TuitionCoaching.Application.Auth;
using TuitionCoaching.Application.Common;
using TuitionCoaching.Application.Common.Interfaces;

namespace TuitionCoaching.API.Controllers;

[ApiController]
[Route("api/auth")]
public class AuthController : ControllerBase
{
    private readonly IAuthService _auth;
    private readonly ICurrentUserService _currentUser;

    public AuthController(IAuthService auth, ICurrentUserService currentUser)
    {
        _auth = auth;
        _currentUser = currentUser;
    }

    private string? Ip => HttpContext.Connection.RemoteIpAddress?.ToString();

    [HttpPost("register")]
    [AllowAnonymous]
    [EnableRateLimiting("auth")]
    public async Task<IActionResult> Register(RegisterRequest request, CancellationToken ct)
        => ToResult(await _auth.RegisterAsync(request, Ip, ct));

    [HttpPost("login")]
    [AllowAnonymous]
    [EnableRateLimiting("auth")]
    public async Task<IActionResult> Login(LoginRequest request, CancellationToken ct)
        => ToResult(await _auth.LoginAsync(request, Ip, ct));

    // provider: google | microsoft | apple
    [HttpPost("external/{provider}")]
    [AllowAnonymous]
    [EnableRateLimiting("auth")]
    public async Task<IActionResult> ExternalLogin(string provider, ExternalLoginRequest request, CancellationToken ct)
        => ToResult(await _auth.ExternalLoginAsync(provider, request, Ip, ct));

    [HttpPost("refresh")]
    [AllowAnonymous]
    [EnableRateLimiting("auth")]
    public async Task<IActionResult> Refresh(RefreshTokenRequest request, CancellationToken ct)
        => ToResult(await _auth.RefreshAsync(request.RefreshToken, Ip, ct));

    [HttpPost("logout")]
    [AllowAnonymous]
    public async Task<IActionResult> Logout(RefreshTokenRequest request, CancellationToken ct)
    {
        await _auth.LogoutAsync(request.RefreshToken, ct);
        return NoContent();
    }

    [HttpPost("change-password")]
    [Authorize]
    public async Task<IActionResult> ChangePassword(ChangePasswordRequest request, CancellationToken ct)
    {
        if (_currentUser.UserId is not { } userId) return Unauthorized();
        return ToResult(await _auth.ChangePasswordAsync(userId, request, Ip, ct));
    }

    // Quick test endpoint: shows what the server reads from your token
    [HttpGet("me")]
    [Authorize]
    public IActionResult Me() => Ok(new
    {
        userId = _currentUser.UserId,
        organizationId = _currentUser.OrganizationId,
        role = _currentUser.Role
    });

    private IActionResult ToResult<T>(Result<T> result)
    {
        if (result.Succeeded) return Ok(result.Value);

        var status = result.ErrorCode switch
        {
            "validation" => StatusCodes.Status400BadRequest,
            "registration_required" => StatusCodes.Status400BadRequest,
            "invalid_credentials" => StatusCodes.Status401Unauthorized,
            "invalid_token" => StatusCodes.Status401Unauthorized,
            "forbidden" => StatusCodes.Status403Forbidden,
            "conflict" => StatusCodes.Status409Conflict,
            "locked_out" => StatusCodes.Status429TooManyRequests,
            "multiple_accounts" => StatusCodes.Status409Conflict,
            _ => StatusCodes.Status400BadRequest
        };

        var problem = new ProblemDetails { Status = status, Title = result.ErrorMessage };
        problem.Extensions["code"] = result.ErrorCode;
        return new ObjectResult(problem) { StatusCode = status };
    }
}