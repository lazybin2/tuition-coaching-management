using TuitionCoaching.Domain.Enums;

namespace TuitionCoaching.Application.Auth;

public record RegisterRequest(
    string Name,
    string Phone,
    string Password,
    string OrganizationName,
    OrganizationType OrganizationType);

public record LoginRequest(string Phone, string Password, Guid? OrganizationId = null);

public record RefreshTokenRequest(string RefreshToken);

public record ChangePasswordRequest(string CurrentPassword, string NewPassword);

// For a new user, Phone/OrganizationName/OrganizationType are required.
// For an existing linked user, only IdToken is needed.
public record ExternalLoginRequest(
    string IdToken,
    string? Name,
    string? Phone,
    string? OrganizationName,
    OrganizationType? OrganizationType);

public record UserInfo(
    Guid Id,
    string Name,
    string Phone,
    string Role,
    Guid OrganizationId,
    OrganizationType OrganizationType,
    bool MustChangePassword);

public record AuthResponse(
    string AccessToken,
    DateTime AccessTokenExpiresAt,
    string RefreshToken,
    UserInfo User);