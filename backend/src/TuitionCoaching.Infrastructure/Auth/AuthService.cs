using System.Text;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using TuitionCoaching.Application.Auth;
using TuitionCoaching.Application.Common;
using TuitionCoaching.Domain.Common;
using TuitionCoaching.Domain.Entities;
using TuitionCoaching.Domain.Enums;
using TuitionCoaching.Infrastructure.Identity;
using TuitionCoaching.Infrastructure.Payments;
using TuitionCoaching.Infrastructure.Persistence;

namespace TuitionCoaching.Infrastructure.Auth;

public class AuthService : IAuthService
{
    private const string InvalidCredentials = "Email or password is incorrect.";
    private const string InvalidSession = "Session is invalid or expired. Please log in again.";
    private const string InvalidLink = "This link is invalid or has expired.";
    private const int MaxEmailsPer10Minutes = 2;

    private sealed record Workspace(Guid OrganizationId, UserRole Role, OrganizationType Type);

    private readonly UserManager<ApplicationUser> _users;
    private readonly AppDbContext _db;
    private readonly TokenService _tokens;
    private readonly ExternalTokenValidator _external;
    private readonly JwtSettings _jwt;
    private readonly PaymentSettings _app;

    public AuthService(
        UserManager<ApplicationUser> users,
        AppDbContext db,
        TokenService tokens,
        ExternalTokenValidator external,
        IOptions<JwtSettings> jwt,
        IOptions<PaymentSettings> app)
    {
        _users = users;
        _db = db;
        _tokens = tokens;
        _external = external;
        _jwt = jwt.Value;
        _app = app.Value;
    }

    // ---------- Register ----------

    public async Task<Result<AuthResponse>> RegisterAsync(RegisterRequest request, string? ip, CancellationToken ct)
    {
        var email = EmailHelper.Normalize(request.Email);
        if (await _users.FindByEmailAsync(email) is not null)
            return Fail("conflict", "This email is already registered.");

        var user = new ApplicationUser { UserName = email, Email = email, Name = request.Name.Trim() };

        var create = await _users.CreateAsync(user, request.Password);
        if (!create.Succeeded) return CreateFailed(create);

        await QueueVerificationAsync(user, ct);
        return Result<AuthResponse>.Success(await IssueAsync(user, null, ip, ct));
    }

    // ---------- Login ----------

    public async Task<Result<AuthResponse>> LoginAsync(LoginRequest request, string? ip, CancellationToken ct)
    {
        var user = await _users.FindByEmailAsync(EmailHelper.Normalize(request.Email));
        if (user is null || !user.IsActive) return Fail("invalid_credentials", InvalidCredentials);

        if (await _users.IsLockedOutAsync(user))
            return Fail("locked_out", "Too many failed attempts. Try again in 15 minutes.");

        // Accounts created with Google/Apple only have no password, so this is false for them
        if (!await _users.CheckPasswordAsync(user, request.Password))
        {
            await _users.AccessFailedAsync(user);
            return Fail("invalid_credentials", InvalidCredentials);
        }

        await _users.ResetAccessFailedCountAsync(user);
        return Result<AuthResponse>.Success(await IssueAsync(user, null, ip, ct));
    }

    // ---------- Social login (Google / Microsoft / Apple) ----------

    public async Task<Result<AuthResponse>> ExternalLoginAsync(
        string provider, ExternalLoginRequest request, string? ip, CancellationToken ct)
    {
        provider = provider.ToLowerInvariant();

        var identity = await _external.ValidateAsync(provider, request.IdToken, ct);
        if (identity is null) return Fail("invalid_token", "Sign-in token is invalid or expired.");

        // 1) This provider account is already linked
        var user = await _users.FindByLoginAsync(provider, identity.Subject);

        if (user is null)
        {
            if (string.IsNullOrWhiteSpace(identity.Email))
                return Fail("validation", "The sign-in provider did not share an email address.");

            var email = EmailHelper.Normalize(identity.Email);
            var existing = await _users.FindByEmailAsync(email);

            if (existing is not null)
            {
                // 2) An account with this email exists. Link only when the provider vouches for the email.
                if (!identity.EmailVerified)
                    return Fail("conflict",
                        "An account with this email already exists. Log in with your password, then link this provider.");

                if (!existing.IsActive) return Fail("forbidden", "This account is disabled.");

                var link = await _users.AddLoginAsync(existing, new UserLoginInfo(provider, identity.Subject, provider));
                if (!link.Succeeded) return Fail("validation", Describe(link));

                if (!existing.EmailConfirmed)
                {
                    // Someone may have registered this email earlier without owning it.
                    // The real owner just proved ownership, so any old password must stop working.
                    if (await _users.HasPasswordAsync(existing)) await _users.RemovePasswordAsync(existing);

                    existing.EmailConfirmed = true;
                    await _users.UpdateAsync(existing);
                    await RevokeAllAsync(existing.Id, ct);
                }

                user = existing;
            }
            else
            {
                // 3) Brand new person
                var name = (request.Name ?? identity.Name ?? email.Split('@')[0]).Trim();
                if (name.Length > 200) name = name[..200];

                var created = new ApplicationUser
                {
                    UserName = email,
                    Email = email,
                    EmailConfirmed = identity.EmailVerified,
                    Name = name
                };

                // The account and its provider link must be created together or not at all
                await using var tx = await _db.Database.BeginTransactionAsync(ct);

                var create = await _users.CreateAsync(created);
                if (!create.Succeeded)
                {
                    await tx.RollbackAsync(ct);
                    return CreateFailed(create);
                }

                var added = await _users.AddLoginAsync(created, new UserLoginInfo(provider, identity.Subject, provider));
                if (!added.Succeeded)
                {
                    await tx.RollbackAsync(ct);
                    return Fail("validation", Describe(added));
                }

                await tx.CommitAsync(ct);

                if (!created.EmailConfirmed) await QueueVerificationAsync(created, ct);
                user = created;
            }
        }

        if (!user.IsActive) return Fail("forbidden", "This account is disabled.");
        return Result<AuthResponse>.Success(await IssueAsync(user, null, ip, ct));
    }

    // ---------- Refresh (rotation and reuse detection) ----------

    public async Task<Result<AuthResponse>> RefreshAsync(string refreshToken, string? ip, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(refreshToken)) return Fail("invalid_token", InvalidSession);

        var hash = TokenService.Hash(refreshToken);
        var stored = await _db.RefreshTokens.AsNoTracking().FirstOrDefaultAsync(t => t.TokenHash == hash, ct);
        if (stored is null) return Fail("invalid_token", InvalidSession);

        // A revoked token used again may be stolen: close every session of this user
        if (stored.RevokedAt is not null)
        {
            await RevokeAllAsync(stored.UserId, ct);
            return Fail("invalid_token", InvalidSession);
        }

        if (stored.ExpiresAt <= DateTime.UtcNow) return Fail("invalid_token", InvalidSession);

        var user = await _users.FindByIdAsync(stored.UserId.ToString());
        if (user is null || !user.IsActive) return Fail("invalid_token", InvalidSession);

        // Atomic claim: when two requests refresh with the same token, only one wins
        var now = DateTime.UtcNow;
        var claimed = await _db.RefreshTokens
            .Where(t => t.Id == stored.Id && t.RevokedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAt, now), ct);

        if (claimed == 0)
        {
            await RevokeAllAsync(stored.UserId, ct);
            return Fail("invalid_token", InvalidSession);
        }

        var response = await IssueAsync(user, stored.OrganizationId, ip, ct);

        var replacement = TokenService.Hash(response.RefreshToken);
        await _db.RefreshTokens
            .Where(t => t.Id == stored.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.ReplacedByTokenHash, replacement), ct);

        return Result<AuthResponse>.Success(response);
    }

    // ---------- Change password ----------

    public async Task<Result<AuthResponse>> ChangePasswordAsync(
        Guid userId, Guid? organizationId, ChangePasswordRequest request, string? ip, CancellationToken ct)
    {
        var user = await _users.FindByIdAsync(userId.ToString());
        if (user is null || !user.IsActive) return Fail("invalid_token", InvalidSession);

        if (!await _users.HasPasswordAsync(user))
            return Fail("validation", "This account has no password yet. Use \"Forgot password\" to set one.");

        var change = await _users.ChangePasswordAsync(user, request.CurrentPassword, request.NewPassword);
        if (!change.Succeeded) return Fail("validation", Describe(change));

        // Log out every other device
        await RevokeAllAsync(user.Id, ct);
        return Result<AuthResponse>.Success(await IssueAsync(user, organizationId, ip, ct));
    }

    // ---------- Switch workspace ----------

    public async Task<Result<AuthResponse>> SwitchWorkspaceAsync(
        Guid userId, Guid organizationId, string? ip, CancellationToken ct)
    {
        var user = await _users.FindByIdAsync(userId.ToString());
        if (user is null || !user.IsActive) return Fail("invalid_token", InvalidSession);

        var workspace = await ResolveWorkspaceAsync(user.Id, organizationId, ct);
        if (workspace is null || workspace.OrganizationId != organizationId)
            return Fail("not_found", "Workspace was not found.");

        return Result<AuthResponse>.Success(await IssueTokensAsync(user, workspace, ip, ct));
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

    // ---------- Email verification ----------

    public async Task<Result<bool>> VerifyEmailAsync(VerifyEmailRequest request, CancellationToken ct)
    {
        var user = await _users.FindByIdAsync(request.UserId.ToString());
        if (user is null) return Result<bool>.Failure("invalid_token", InvalidLink);
        if (user.EmailConfirmed) return Result<bool>.Success(true);

        var token = DecodeToken(request.Token);
        if (token is null) return Result<bool>.Failure("invalid_token", InvalidLink);

        var confirm = await _users.ConfirmEmailAsync(user, token);
        return confirm.Succeeded
            ? Result<bool>.Success(true)
            : Result<bool>.Failure("invalid_token", InvalidLink);
    }

    public async Task<Result<bool>> ResendVerificationAsync(string email, CancellationToken ct)
    {
        var user = await _users.FindByEmailAsync(EmailHelper.Normalize(email));
        if (user is { IsActive: true, EmailConfirmed: false }) await QueueVerificationAsync(user, ct);

        return Result<bool>.Success(true);
    }

    // ---------- Forgot / reset password ----------

    public async Task<Result<bool>> ForgotPasswordAsync(string email, CancellationToken ct)
    {
        var normalized = EmailHelper.Normalize(email);
        var user = await _users.FindByEmailAsync(normalized);

        if (user is { IsActive: true } && !await TooManyEmailsAsync(normalized, NotificationType.PasswordReset, ct))
        {
            var token = await _users.GeneratePasswordResetTokenAsync(user);
            var link = $"{_app.FrontendBaseUrl.TrimEnd('/')}/reset-password?uid={user.Id}&token={Base64UrlEncoder.Encode(token)}";

            var body = new StringBuilder()
                .AppendLine($"প্রিয় {user.Name},")
                .AppendLine()
                .AppendLine("নতুন password বানাতে নিচের link-এ ক্লিক করুন (২৪ ঘণ্টা কার্যকর):")
                .AppendLine(link)
                .AppendLine()
                .AppendLine("আপনি এটি চেয়ে না থাকলে এই email উপেক্ষা করুন, আপনার password বদলাবে না।")
                .ToString();

            await QueueEmailAsync(user, NotificationType.PasswordReset, "Password reset / পাসওয়ার্ড রিসেট", body, ct);
        }

        return Result<bool>.Success(true);
    }

    public async Task<Result<bool>> ResetPasswordAsync(ResetPasswordRequest request, CancellationToken ct)
    {
        var user = await _users.FindByIdAsync(request.UserId.ToString());
        var token = DecodeToken(request.Token);
        if (user is null || !user.IsActive || token is null) return Result<bool>.Failure("invalid_token", InvalidLink);

        var reset = await _users.ResetPasswordAsync(user, token, request.NewPassword);
        if (!reset.Succeeded)
        {
            return reset.Errors.Any(e => e.Code == "InvalidToken")
                ? Result<bool>.Failure("invalid_token", InvalidLink)
                : Result<bool>.Failure("validation", Describe(reset));
        }

        // The link came to this email, so it also proves the person owns it
        if (!user.EmailConfirmed)
        {
            user.EmailConfirmed = true;
            await _users.UpdateAsync(user);
        }

        await _users.SetLockoutEndDateAsync(user, null);
        await _users.ResetAccessFailedCountAsync(user);
        await RevokeAllAsync(user.Id, ct);

        return Result<bool>.Success(true);
    }

    // ---------- Link Google / Microsoft / Apple to a logged-in account ----------

    public async Task<Result<bool>> LinkExternalAsync(Guid userId, string provider, string idToken, CancellationToken ct)
    {
        provider = provider.ToLowerInvariant();

        var identity = await _external.ValidateAsync(provider, idToken, ct);
        if (identity is null)
            return Result<bool>.Failure("invalid_token", "Sign-in token is invalid or expired.");

        var existing = await _users.FindByLoginAsync(provider, identity.Subject);
        if (existing is not null)
        {
            return existing.Id == userId
                ? Result<bool>.Success(true)
                : Result<bool>.Failure("conflict", "This account is already linked to another user.");
        }

        var user = await _users.FindByIdAsync(userId.ToString());
        if (user is null) return Result<bool>.Failure("invalid_token", InvalidSession);

        var add = await _users.AddLoginAsync(user, new UserLoginInfo(provider, identity.Subject, provider));
        return add.Succeeded
            ? Result<bool>.Success(true)
            : Result<bool>.Failure("validation", Describe(add));
    }

    // ---------- Helpers: sessions ----------

    // Picks the workspace the person works in: the preferred one if they still belong to it,
    // otherwise their oldest active one. Null means a personal account without a workspace.
    private async Task<Workspace?> ResolveWorkspaceAsync(Guid userId, Guid? preferred, CancellationToken ct)
    {
        var rows = await _db.Memberships.AsNoTracking()
            .Where(m => m.UserId == userId && m.IsActive)
            .Join(_db.Organizations.Where(o => o.IsActive), m => m.OrganizationId, o => o.Id,
                (m, o) => new { m.OrganizationId, m.Role, o.Type, m.CreatedAt })
            .OrderBy(x => x.CreatedAt)
            .ToListAsync(ct);

        var pick = rows.FirstOrDefault(r => r.OrganizationId == preferred) ?? rows.FirstOrDefault();
        return pick is null ? null : new Workspace(pick.OrganizationId, pick.Role, pick.Type);
    }

    private async Task<AuthResponse> IssueAsync(
        ApplicationUser user, Guid? preferredOrganizationId, string? ip, CancellationToken ct)
    {
        var workspace = await ResolveWorkspaceAsync(user.Id, preferredOrganizationId, ct);
        return await IssueTokensAsync(user, workspace, ip, ct);
    }

    private async Task<AuthResponse> IssueTokensAsync(
        ApplicationUser user, Workspace? workspace, string? ip, CancellationToken ct)
    {
        var role = workspace?.Role.ToString() ?? PersonalRole(user);

        var (accessToken, expiresAt) = _tokens.CreateAccessToken(
            user, role, workspace?.OrganizationId, workspace?.Type);

        var rawRefresh = TokenService.GenerateRefreshToken();

        _db.RefreshTokens.Add(new RefreshToken
        {
            UserId = user.Id,
            OrganizationId = workspace?.OrganizationId,
            TokenHash = TokenService.Hash(rawRefresh),
            ExpiresAt = DateTime.UtcNow.AddDays(_jwt.RefreshTokenDays),
            CreatedByIp = ip
        });
        await _db.SaveChangesAsync(ct);

        var info = new UserInfo(
            user.Id, user.Email ?? string.Empty, user.EmailConfirmed, user.Name,
            user.AccountType, user.IsPlatformAdmin, role,
            workspace?.OrganizationId, workspace?.Type);

        return new AuthResponse(accessToken, expiresAt, rawRefresh, info);
    }

    // Students and guardians have no workspace: their role comes from the role they chose
    private static string? PersonalRole(ApplicationUser user) => user.AccountType switch
    {
        AccountType.Student => nameof(UserRole.Student),
        AccountType.Guardian => nameof(UserRole.Guardian),
        _ => null
    };

    private Task<int> RevokeAllAsync(Guid userId, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        return _db.RefreshTokens
            .Where(t => t.UserId == userId && t.RevokedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAt, now), ct);
    }

    // ---------- Helpers: email ----------

    private async Task QueueVerificationAsync(ApplicationUser user, CancellationToken ct)
    {
        var email = user.Email ?? string.Empty;
        if (await TooManyEmailsAsync(email, NotificationType.EmailVerification, ct)) return;

        var token = await _users.GenerateEmailConfirmationTokenAsync(user);
        var link = $"{_app.FrontendBaseUrl.TrimEnd('/')}/verify-email?uid={user.Id}&token={Base64UrlEncoder.Encode(token)}";

        var body = new StringBuilder()
            .AppendLine($"প্রিয় {user.Name},")
            .AppendLine()
            .AppendLine("আপনার email যাচাই করতে নিচের link-এ ক্লিক করুন (২৪ ঘণ্টা কার্যকর):")
            .AppendLine(link)
            .AppendLine()
            .AppendLine("আপনি এই account না খুলে থাকলে এই email উপেক্ষা করুন।")
            .ToString();

        await QueueEmailAsync(user, NotificationType.EmailVerification, "Verify your email / ইমেইল যাচাই করুন", body, ct);
    }

    private async Task QueueEmailAsync(
        ApplicationUser user, NotificationType type, string subject, string body, CancellationToken ct)
    {
        // Platform emails belong to no institution (see SystemTenant)
        _db.Notifications.Add(new Notification
        {
            OrganizationId = SystemTenant.Id,
            Type = type,
            ToAddress = user.Email ?? string.Empty,
            Subject = subject,
            Body = body,
            DedupeKey = $"{type}:{user.Id}:{Guid.NewGuid():N}"
        });

        await _db.SaveChangesAsync(ct);
    }

    // Stops anyone from using our server to flood one inbox
    private async Task<bool> TooManyEmailsAsync(string email, NotificationType type, CancellationToken ct)
    {
        var since = DateTime.UtcNow.AddMinutes(-10);

        var count = await _db.Notifications.IgnoreQueryFilters().AsNoTracking()
            .CountAsync(n => n.ToAddress == email && n.Type == type && n.CreatedAt > since, ct);

        return count >= MaxEmailsPer10Minutes;
    }

    private static string? DecodeToken(string encoded)
    {
        try { return Base64UrlEncoder.Decode(encoded); }
        catch (Exception ex) when (ex is FormatException or ArgumentException) { return null; }
    }

    // ---------- Helpers: results ----------

    private static string Describe(IdentityResult result)
        => string.Join(" ", result.Errors.Select(e => e.Description));

    private static Result<AuthResponse> CreateFailed(IdentityResult result)
        => result.Errors.Any(e => e.Code is "DuplicateUserName" or "DuplicateEmail")
            ? Fail("conflict", "This email is already registered.")
            : Fail("validation", Describe(result));

    private static Result<AuthResponse> Fail(string code, string message)
        => Result<AuthResponse>.Failure(code, message);
}