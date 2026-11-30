using TuitionCoaching.Domain.Enums;

namespace TuitionCoaching.Application.Auth;

public record RegisterRequest(string Name, string Email, string Password);

public record LoginRequest(string Email, string Password);

public record RefreshTokenRequest(string RefreshToken);

public record ChangePasswordRequest(string CurrentPassword, string NewPassword);

// Name is optional: the provider's name is used when it is empty
public record ExternalLoginRequest(string IdToken, string? Name);

public record LinkExternalRequest(string IdToken);

public record VerifyEmailRequest(Guid UserId, string Token);

public record EmailRequest(string Email);

public record ResetPasswordRequest(Guid UserId, string Token, string NewPassword);

// Role is the role in the CURRENT workspace (Owner, Teacher...) or Student/Guardian for personal accounts.
// OrganizationId and OrganizationType are null when no workspace is active.
public record UserInfo(
    Guid Id,
    string Email,
    bool EmailVerified,
    string Name,
    AccountType? AccountType,
    bool IsPlatformAdmin,
    string? Role,
    Guid? OrganizationId,
    OrganizationType? OrganizationType);

public record AuthResponse(
    string AccessToken,
    DateTime AccessTokenExpiresAt,
    string RefreshToken,
    UserInfo User);