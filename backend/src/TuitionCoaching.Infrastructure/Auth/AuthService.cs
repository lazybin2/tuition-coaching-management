using FluentValidation;
using FluentValidation.Results;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using TuitionCoaching.Application.Auth;
using TuitionCoaching.Application.Common;
using TuitionCoaching.Domain.Entities;
using TuitionCoaching.Domain.Enums;
using TuitionCoaching.Infrastructure.Identity;
using TuitionCoaching.Infrastructure.Persistence;

namespace TuitionCoaching.Infrastructure.Auth;

public class AuthService : IAuthService
{
    private const string InvalidCredentials = "Phone number or password is incorrect.";
    private const string InvalidRefresh = "Session is invalid or expired. Please log in again.";

    private sealed record OrgInfo(OrganizationType Type, bool IsActive);

    private readonly UserManager<ApplicationUser> _users;
    private readonly AppDbContext _db;
    private readonly TokenService _tokens;
    private readonly ExternalTokenValidator _external;
    private readonly JwtSettings _jwt;
    private readonly IValidator<RegisterRequest> _registerValidator;
    private readonly IValidator<LoginRequest> _loginValidator;
    private readonly IValidator<ChangePasswordRequest> _changePasswordValidator;
    private readonly IValidator<ExternalLoginRequest> _externalValidator;

    public AuthService(
        UserManager<ApplicationUser> users,
        AppDbContext db,
        TokenService tokens,
        ExternalTokenValidator external,
        IOptions<JwtSettings> jwt,
        IValidator<RegisterRequest> registerValidator,
        IValidator<LoginRequest> loginValidator,
        IValidator<ChangePasswordRequest> changePasswordValidator,
        IValidator<ExternalLoginRequest> externalValidator)
    {
        _users = users;
        _db = db;
        _tokens = tokens;
        _external = external;
        _jwt = jwt.Value;
        _registerValidator = registerValidator;
        _loginValidator = loginValidator;
        _changePasswordValidator = changePasswordValidator;
        _externalValidator = externalValidator;
    }

    // ---------- Register ----------

    public async Task<Result<AuthResponse>> RegisterAsync(RegisterRequest request, string? ip, CancellationToken ct)
    {
        var validation = await _registerValidator.ValidateAsync(request, ct);
        if (!validation.IsValid) return Invalid(validation);

        var phone = PhoneHelper.Normalize(request.Phone);
        if (await _users.FindByNameAsync(phone) is not null)
            return Fail("conflict", "This phone number is already registered.");

        return await CreateOwnerAsync(
            request.Name, phone, request.OrganizationName, request.OrganizationType,
            request.Password, email: null, login: null, ip, ct);
    }

    // ---------- Login ----------

    public async Task<Result<AuthResponse>> LoginAsync(LoginRequest request, string? ip, CancellationToken ct)
    {
        var validation = await _loginValidator.ValidateAsync(request, ct);
        if (!validation.IsValid) return Invalid(validation);

        var user = await _users.FindByNameAsync(PhoneHelper.Normalize(request.Phone));
        if (user is null || !user.IsActive) return Fail("invalid_credentials", InvalidCredentials);

        if (await _users.IsLockedOutAsync(user))
            return Fail("locked_out", "Too many failed attempts. Try again in 15 minutes.");

        if (!await _users.CheckPasswordAsync(user, request.Password))
        {
            await _users.AccessFailedAsync(user);
            return Fail("invalid_credentials", InvalidCredentials);
        }

        await _users.ResetAccessFailedCountAsync(user);
        return await SignInAsync(user, ip, ct);
    }

    // ---------- Social login (Google / Microsoft / Apple) ----------

    public async Task<Result<AuthResponse>> ExternalLoginAsync(
        string provider, ExternalLoginRequest request, string? ip, CancellationToken ct)
    {
        var validation = await _externalValidator.ValidateAsync(request, ct);
        if (!validation.IsValid) return Invalid(validation);

        provider = provider.ToLowerInvariant();
        var identity = await _external.ValidateAsync(provider, request.IdToken, ct);
        if (identity is null) return Fail("invalid_token", "Sign-in token is invalid or expired.");

        // 1) Already linked to this provider account
        var user = await _users.FindByLoginAsync(provider, identity.Subject);

        // 2) Link by VERIFIED email, only when exactly one active user has it
        if (user is null && identity.Email is not null && identity.EmailVerified)
        {
            var normalized = _users.NormalizeEmail(identity.Email);
            var matches = await _users.Users
                .Where(u => u.NormalizedEmail == normalized && u.IsActive)
                .Take(2)
                .ToListAsync(ct);

            if (matches.Count == 1)
            {
                user = matches[0];
                await _users.AddLoginAsync(user, new UserLoginInfo(provider, identity.Subject, provider));
            }
        }

        if (user is not null) return await SignInAsync(user, ip, ct);

        // 3) New user: register a new institution owner
        if (string.IsNullOrWhiteSpace(request.Phone)
            || string.IsNullOrWhiteSpace(request.OrganizationName)
            || request.OrganizationType is null)
        {
            return Fail("registration_required",
                "No account found. Provide phone, institution name and institution type to register.");
        }

        if (!PhoneHelper.IsValid(request.Phone)) return Fail("validation", "Phone number is not valid.");

        var phone = PhoneHelper.Normalize(request.Phone);
        if (await _users.FindByNameAsync(phone) is not null)
            return Fail("conflict", "This phone number is already registered.");

        var name = (request.Name ?? identity.Name ?? "Owner").Trim();
        if (name.Length > 200) name = name[..200];

        return await CreateOwnerAsync(
            name, phone, request.OrganizationName, request.OrganizationType.Value,
            password: null,
            email: identity.EmailVerified ? identity.Email : null,
            login: new UserLoginInfo(provider, identity.Subject, provider),
            ip, ct);
    }

    // ---------- Refresh (with rotation and reuse detection) ----------

    public async Task<Result<AuthResponse>> RefreshAsync(string refreshToken, string? ip, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(refreshToken)) return Fail("invalid_token", InvalidRefresh);

        var hash = TokenService.Hash(refreshToken);
        var stored = await _db.RefreshTokens.FirstOrDefaultAsync(t => t.TokenHash == hash, ct);
        if (stored is null) return Fail("invalid_token", InvalidRefresh);

        // A revoked token being used again means it may be stolen: revoke the whole family
        if (stored.RevokedAt is not null)
        {
            await RevokeAllAsync(stored.UserId, ct);
            return Fail("invalid_token", InvalidRefresh);
        }

        if (stored.ExpiresAt <= DateTime.UtcNow) return Fail("invalid_token", InvalidRefresh);

        var user = await _users.FindByIdAsync(stored.UserId.ToString());
        if (user is null) return Fail("invalid_token", InvalidRefresh);

        stored.RevokedAt = DateTime.UtcNow; // saved together with the new token below
        var result = await SignInAsync(user, ip, ct);
        if (!result.Succeeded) return result;

        stored.ReplacedByTokenHash = TokenService.Hash(result.Value!.RefreshToken);
        await _db.SaveChangesAsync(ct);
        return result;
    }

    // ---------- Change password ----------

    public async Task<Result<AuthResponse>> ChangePasswordAsync(
        Guid userId, ChangePasswordRequest request, string? ip, CancellationToken ct)
    {
        var validation = await _changePasswordValidator.ValidateAsync(request, ct);
        if (!validation.IsValid) return Invalid(validation);

        var user = await _users.FindByIdAsync(userId.ToString());
        if (user is null) return Fail("invalid_token", InvalidRefresh);

        var change = await _users.ChangePasswordAsync(user, request.CurrentPassword, request.NewPassword);
        if (!change.Succeeded)
            return Fail("validation", string.Join(" ", change.Errors.Select(e => e.Description)));

        user.MustChangePassword = false;
        await _users.UpdateAsync(user);

        // Log out every other device
        await RevokeAllAsync(user.Id, ct);
        return await SignInAsync(user, ip, ct);
    }

    // ---------- Logout ----------

    public async Task LogoutAsync(string refreshToken, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(refreshToken)) return;

        var hash = TokenService.Hash(refreshToken);
        var now = DateTime.UtcNow;
        await _db.RefreshTokens
            .Where(t => t.TokenHash == hash && t.RevokedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAt, now), ct);
    }

    // ---------- Helpers ----------

    private async Task<Result<AuthResponse>> CreateOwnerAsync(
        string name, string phone, string organizationName, OrganizationType type,
        string? password, string? email, UserLoginInfo? login, string? ip, CancellationToken ct)
    {
        // Organization and owner must be created together or not at all
        await using var tx = await _db.Database.BeginTransactionAsync(ct);

        var organization = new Organization
        {
            Name = organizationName.Trim(),
            Type = type,
            Phone = phone
        };
        _db.Organizations.Add(organization);
        await _db.SaveChangesAsync(ct);

        var user = new ApplicationUser
        {
            UserName = phone,
            PhoneNumber = phone,
            Name = name.Trim(),
            Email = email,
            EmailConfirmed = email is not null,
            OrganizationId = organization.Id,
            Role = UserRole.Owner
        };

        var create = password is null
            ? await _users.CreateAsync(user)
            : await _users.CreateAsync(user, password);

        if (!create.Succeeded)
        {
            await tx.RollbackAsync(ct);
            return Fail("validation", string.Join(" ", create.Errors.Select(e => e.Description)));
        }

        if (login is not null)
        {
            var link = await _users.AddLoginAsync(user, login);
            if (!link.Succeeded)
            {
                await tx.RollbackAsync(ct);
                return Fail("validation", string.Join(" ", link.Errors.Select(e => e.Description)));
            }
        }

        await tx.CommitAsync(ct);
        return Result<AuthResponse>.Success(await IssueTokensAsync(user, organization.Type, ip, ct));
    }

    private async Task<Result<AuthResponse>> SignInAsync(ApplicationUser user, string? ip, CancellationToken ct)
    {
        if (!user.IsActive) return Fail("forbidden", "This account is disabled.");

        var org = await _db.Organizations
            .AsNoTracking()
            .Where(o => o.Id == user.OrganizationId)
            .Select(o => new OrgInfo(o.Type, o.IsActive))
            .FirstOrDefaultAsync(ct);

        if (org is null || !org.IsActive) return Fail("forbidden", "This institution is not active.");

        return Result<AuthResponse>.Success(await IssueTokensAsync(user, org.Type, ip, ct));
    }

    private async Task<AuthResponse> IssueTokensAsync(
        ApplicationUser user, OrganizationType orgType, string? ip, CancellationToken ct)
    {
        var (accessToken, expiresAt) = _tokens.CreateAccessToken(user, orgType);
        var rawRefresh = TokenService.GenerateRefreshToken();

        _db.RefreshTokens.Add(new RefreshToken
        {
            UserId = user.Id,
            TokenHash = TokenService.Hash(rawRefresh),
            ExpiresAt = DateTime.UtcNow.AddDays(_jwt.RefreshTokenDays),
            CreatedByIp = ip
        });
        await _db.SaveChangesAsync(ct);

        var info = new UserInfo(
            user.Id, user.Name, user.UserName ?? string.Empty, user.Role.ToString(),
            user.OrganizationId, orgType, user.MustChangePassword);

        return new AuthResponse(accessToken, expiresAt, rawRefresh, info);
    }

    private Task<int> RevokeAllAsync(Guid userId, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        return _db.RefreshTokens
            .Where(t => t.UserId == userId && t.RevokedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAt, now), ct);
    }

    private static Result<AuthResponse> Fail(string code, string message)
        => Result<AuthResponse>.Failure(code, message);

    private static Result<AuthResponse> Invalid(ValidationResult validation)
        => Fail("validation", string.Join(" ", validation.Errors.Select(e => e.ErrorMessage)));
}