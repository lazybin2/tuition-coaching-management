using TuitionCoaching.Application.Common;

namespace TuitionCoaching.Application.Auth;

public interface IAuthService
{
    Task<Result<AuthResponse>> RegisterAsync(RegisterRequest request, string? ip, CancellationToken ct);
    Task<Result<AuthResponse>> LoginAsync(LoginRequest request, string? ip, CancellationToken ct);
    Task<Result<AuthResponse>> ExternalLoginAsync(string provider, ExternalLoginRequest request, string? ip, CancellationToken ct);
    Task<Result<AuthResponse>> RefreshAsync(string refreshToken, string? ip, CancellationToken ct);
    Task<Result<AuthResponse>> ChangePasswordAsync(Guid userId, Guid? organizationId, ChangePasswordRequest request, string? ip, CancellationToken ct);
    Task<Result<AuthResponse>> SwitchWorkspaceAsync(Guid userId, Guid organizationId, string? ip, CancellationToken ct);
    Task LogoutAsync(string refreshToken, CancellationToken ct);

    Task<Result<bool>> VerifyEmailAsync(VerifyEmailRequest request, CancellationToken ct);

    // The next three always answer "ok", so nobody can find out which emails are registered
    Task<Result<bool>> ResendVerificationAsync(string email, CancellationToken ct);
    Task<Result<bool>> ForgotPasswordAsync(string email, CancellationToken ct);
    Task<Result<bool>> ResetPasswordAsync(ResetPasswordRequest request, CancellationToken ct);

    Task<Result<bool>> LinkExternalAsync(Guid userId, string provider, string idToken, CancellationToken ct);
}