using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using TuitionCoaching.Application.Auth;
using TuitionCoaching.Application.Common;
using TuitionCoaching.Infrastructure.Identity;

namespace TuitionCoaching.Infrastructure.Auth;

public partial class AuthService
{
    private sealed record AccountSearch(List<ApplicationUser> Matched, int Locked, int Total);

    // Finds every active account that uses this phone number and checks the password against each.
    // The failed-attempt counter increases only when NO account matched, so a guardian with
    // two institutions does not lock the other account by logging into one.
    private async Task<AccountSearch> FindAccountsAsync(
        string phone, string password, Guid? organizationId, CancellationToken ct)
    {
        var candidates = await _users.Users
            .Where(u => u.PhoneNumber == phone && u.IsActive
                        && (organizationId == null || u.OrganizationId == organizationId))
            .Take(10)
            .ToListAsync(ct);

        var matched = new List<ApplicationUser>();
        var locked = 0;
        var failed = new List<ApplicationUser>();

        foreach (var user in candidates)
        {
            if (await _users.IsLockedOutAsync(user)) { locked++; continue; }

            if (await _users.CheckPasswordAsync(user, password)) matched.Add(user);
            else failed.Add(user);
        }

        if (matched.Count == 0)
        {
            foreach (var user in failed) await _users.AccessFailedAsync(user);
        }

        return new AccountSearch(matched, locked, candidates.Count);
    }

    public async Task<Result<AuthResponse>> LoginAsync(LoginRequest request, string? ip, CancellationToken ct)
    {
        var validation = await _loginValidator.ValidateAsync(request, ct);
        if (!validation.IsValid) return Invalid(validation);

        var phone = PhoneHelper.Normalize(request.Phone);
        var found = await FindAccountsAsync(phone, request.Password, request.OrganizationId, ct);

        if (found.Matched.Count == 0)
        {
            return found.Total > 0 && found.Locked == found.Total
                ? Fail("locked_out", "Too many failed attempts. Try again in 15 minutes.")
                : Fail("invalid_credentials", InvalidCredentials);
        }

        if (found.Matched.Count > 1)
            return Fail("multiple_accounts", "This phone number is used in more than one institution. Please choose one.");

        var user = found.Matched[0];
        await _users.ResetAccessFailedCountAsync(user);
        return await SignInAsync(user, ip, ct);
    }

    // Returns the institutions behind a phone number, only after the password is verified
    public async Task<Result<IReadOnlyList<AccountChoice>>> ListAccountsAsync(LoginRequest request, CancellationToken ct)
    {
        var validation = await _loginValidator.ValidateAsync(request, ct);
        if (!validation.IsValid)
            return Result<IReadOnlyList<AccountChoice>>.Failure("validation",
                string.Join(" ", validation.Errors.Select(e => e.ErrorMessage)));

        var found = await FindAccountsAsync(PhoneHelper.Normalize(request.Phone), request.Password, null, ct);
        if (found.Matched.Count == 0)
            return Result<IReadOnlyList<AccountChoice>>.Failure("invalid_credentials", InvalidCredentials);

        var orgIds = found.Matched.Select(u => u.OrganizationId).Distinct().ToList();
        var names = await _db.Organizations.AsNoTracking()
            .Where(o => orgIds.Contains(o.Id))
            .ToDictionaryAsync(o => o.Id, o => o.Name, ct);

        IReadOnlyList<AccountChoice> choices = found.Matched
            .Select(u => new AccountChoice(
                u.OrganizationId, names.GetValueOrDefault(u.OrganizationId, string.Empty), u.Role.ToString()))
            .ToList();

        return Result<IReadOnlyList<AccountChoice>>.Success(choices);
    }

    // A logged-in user (any role) links a Google / Microsoft / Apple account.
    // After that, the same user can sign in with one click.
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
        if (user is null) return Result<bool>.Failure("invalid_token", InvalidRefresh);

        var add = await _users.AddLoginAsync(user, new UserLoginInfo(provider, identity.Subject, provider));
        return add.Succeeded
            ? Result<bool>.Success(true)
            : Result<bool>.Failure("validation", string.Join(" ", add.Errors.Select(e => e.Description)));
    }
}