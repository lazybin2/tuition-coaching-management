using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using TuitionCoaching.Application.Auth;
using TuitionCoaching.Application.Common.Interfaces;

namespace TuitionCoaching.API.Controllers;

[Route("api/auth")]
public class AuthController : ApiControllerBase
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
        return ToResult(await _auth.ChangePasswordAsync(userId, _currentUser.OrganizationId, request, Ip, ct));
    }

    // ---------- Email verification and password reset ----------

    [HttpPost("verify-email")]
    [AllowAnonymous]
    [EnableRateLimiting("auth")]
    public async Task<IActionResult> VerifyEmail(VerifyEmailRequest request, CancellationToken ct)
        => ToResult(await _auth.VerifyEmailAsync(request, ct));

    [HttpPost("resend-verification")]
    [AllowAnonymous]
    [EnableRateLimiting("auth")]
    public async Task<IActionResult> ResendVerification(EmailRequest request, CancellationToken ct)
        => ToResult(await _auth.ResendVerificationAsync(request.Email, ct));

    [HttpPost("forgot-password")]
    [AllowAnonymous]
    [EnableRateLimiting("auth")]
    public async Task<IActionResult> ForgotPassword(EmailRequest request, CancellationToken ct)
        => ToResult(await _auth.ForgotPasswordAsync(request.Email, ct));

    [HttpPost("reset-password")]
    [AllowAnonymous]
    [EnableRateLimiting("auth")]
    public async Task<IActionResult> ResetPassword(ResetPasswordRequest request, CancellationToken ct)
        => ToResult(await _auth.ResetPasswordAsync(request, ct));

    // Link Google / Microsoft / Apple to the logged-in account
    [HttpPost("link/{provider}")]
    [Authorize]
    [EnableRateLimiting("auth")]
    public async Task<IActionResult> Link(string provider, LinkExternalRequest request, CancellationToken ct)
    {
        if (_currentUser.UserId is not { } userId) return Unauthorized();
        return ToResult(await _auth.LinkExternalAsync(userId, provider, request.IdToken, ct));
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
}