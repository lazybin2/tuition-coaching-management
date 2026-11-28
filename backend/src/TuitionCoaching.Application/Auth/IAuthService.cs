using TuitionCoaching.Application.Common;

namespace TuitionCoaching.Application.Auth;

public interface IAuthService
{
    Task<Result<AuthResponse>> RegisterAsync(RegisterRequest request, string? ip, CancellationToken ct);
    Task<Result<AuthResponse>> LoginAsync(LoginRequest request, string? ip, CancellationToken ct);
    Task<Result<AuthResponse>> ExternalLoginAsync(string provider, ExternalLoginRequest request, string? ip, CancellationToken ct);
    Task<Result<AuthResponse>> RefreshAsync(string refreshToken, string? ip, CancellationToken ct);
    Task<Result<AuthResponse>> ChangePasswordAsync(Guid userId, ChangePasswordRequest request, string? ip, CancellationToken ct);
    Task LogoutAsync(string refreshToken, CancellationToken ct);
    Task<Result<IReadOnlyList<AccountChoice>>> ListAccountsAsync(LoginRequest request, CancellationToken ct);
    Task<Result<bool>> LinkExternalAsync(Guid userId, string provider, string idToken, CancellationToken ct);
}