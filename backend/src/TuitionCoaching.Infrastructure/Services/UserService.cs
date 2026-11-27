using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using TuitionCoaching.Application.Common;
using TuitionCoaching.Application.Common.Interfaces;
using TuitionCoaching.Application.Users;
using TuitionCoaching.Domain.Enums;
using TuitionCoaching.Infrastructure.Auth;
using TuitionCoaching.Infrastructure.Identity;
using TuitionCoaching.Infrastructure.Persistence;

namespace TuitionCoaching.Infrastructure.Services;

public class UserService : IUserService
{
    // Only these roles are managed here. Owner, Student and Guardian are never touched.
    private static readonly UserRole[] ManagedRoles = { UserRole.Teacher, UserRole.Accountant, UserRole.Staff };

    private readonly UserManager<ApplicationUser> _users;
    private readonly AppDbContext _db;
    private readonly ICurrentUserService _currentUser;

    public UserService(UserManager<ApplicationUser> users, AppDbContext db, ICurrentUserService currentUser)
    {
        _users = users;
        _db = db;
        _currentUser = currentUser;
    }

    public async Task<Result<PagedResult<UserDto>>> ListAsync(UserListQuery query, CancellationToken ct)
    {
        if (_currentUser.OrganizationId is not { } orgId) return Failures.Forbidden<PagedResult<UserDto>>();

        var (page, pageSize) = QueryHelpers.NormalizePaging(query.Page, query.PageSize);

        // Users are NOT covered by the global tenant filter, so we filter by organization manually
        var q = _users.Users.AsNoTracking()
            .Where(u => u.OrganizationId == orgId && ManagedRoles.Contains(u.Role));

        if (query.Role is { } role) q = q.Where(u => u.Role == role);
        if (query.IsActive is { } active) q = q.Where(u => u.IsActive == active);

        var total = await q.CountAsync(ct);

        var rows = await q
            .OrderBy(u => u.Name).ThenBy(u => u.Id)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(u => new
            {
                u.Id, u.Name, Phone = u.UserName, u.Role, u.IsActive, u.MustChangePassword, u.CreatedAt
            })
            .ToListAsync(ct);

        var items = rows
            .Select(r => new UserDto(r.Id, r.Name, r.Phone ?? string.Empty, r.Role, r.IsActive, r.MustChangePassword, r.CreatedAt))
            .ToList();

        return Result<PagedResult<UserDto>>.Success(new PagedResult<UserDto>(items, page, pageSize, total));
    }

    public async Task<Result<UserWithPasswordResponse>> CreateAsync(CreateUserRequest request, CancellationToken ct)
    {
        if (_currentUser.OrganizationId is not { } orgId) return Failures.Forbidden<UserWithPasswordResponse>();

        var phone = PhoneHelper.Normalize(request.Phone);
        if (await _users.FindByNameAsync(phone) is not null)
            return Failures.Conflict<UserWithPasswordResponse>("This phone number is already registered.");

        var temporaryPassword = PasswordGenerator.Generate();

        var user = new ApplicationUser
        {
            UserName = phone,
            PhoneNumber = phone,
            Name = request.Name.Trim(),
            OrganizationId = orgId,
            Role = request.Role,
            MustChangePassword = true
        };

        var create = await _users.CreateAsync(user, temporaryPassword);
        if (!create.Succeeded)
        {
            // A parallel request may have taken the same phone number
            if (create.Errors.Any(e => e.Code == "DuplicateUserName"))
                return Failures.Conflict<UserWithPasswordResponse>("This phone number is already registered.");

            return Failures.Validation<UserWithPasswordResponse>(
                string.Join(" ", create.Errors.Select(e => e.Description)));
        }

        return Result<UserWithPasswordResponse>.Success(new UserWithPasswordResponse(ToDto(user), temporaryPassword));
    }

    public async Task<Result<UserDto>> UpdateAsync(Guid id, UpdateUserRequest request, CancellationToken ct)
    {
        if (_currentUser.OrganizationId is not { } orgId) return Failures.Forbidden<UserDto>();

        var user = await FindManagedAsync(id, orgId, ct);
        if (user is null) return Failures.NotFound<UserDto>("User");

        var wasActive = user.IsActive;
        user.Name = request.Name.Trim();
        user.IsActive = request.IsActive;

        var update = await _users.UpdateAsync(user);
        if (!update.Succeeded)
            return Failures.Validation<UserDto>(string.Join(" ", update.Errors.Select(e => e.Description)));

        // A disabled user must not be able to refresh the session
        if (wasActive && !request.IsActive) await RevokeAllTokensAsync(user.Id, ct);

        return Result<UserDto>.Success(ToDto(user));
    }

    public async Task<Result<UserWithPasswordResponse>> ResetPasswordAsync(Guid id, CancellationToken ct)
    {
        if (_currentUser.OrganizationId is not { } orgId) return Failures.Forbidden<UserWithPasswordResponse>();

        var user = await FindManagedAsync(id, orgId, ct);
        if (user is null) return Failures.NotFound<UserWithPasswordResponse>("User");

        var temporaryPassword = PasswordGenerator.Generate();
        user.PasswordHash = _users.PasswordHasher.HashPassword(user, temporaryPassword);
        user.MustChangePassword = true;

        var update = await _users.UpdateAsync(user);
        if (!update.Succeeded)
            return Failures.Validation<UserWithPasswordResponse>(
                string.Join(" ", update.Errors.Select(e => e.Description)));

        await _users.UpdateSecurityStampAsync(user);
        await _users.SetLockoutEndDateAsync(user, null);
        await _users.ResetAccessFailedCountAsync(user);
        await RevokeAllTokensAsync(user.Id, ct);

        return Result<UserWithPasswordResponse>.Success(new UserWithPasswordResponse(ToDto(user), temporaryPassword));
    }

    // ---------- Helpers ----------

    private Task<ApplicationUser?> FindManagedAsync(Guid id, Guid orgId, CancellationToken ct)
        => _users.Users.FirstOrDefaultAsync(
            u => u.Id == id && u.OrganizationId == orgId && ManagedRoles.Contains(u.Role), ct);

    private Task<int> RevokeAllTokensAsync(Guid userId, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        return _db.RefreshTokens
            .Where(t => t.UserId == userId && t.RevokedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAt, now), ct);
    }

    private static UserDto ToDto(ApplicationUser u)
        => new(u.Id, u.Name, u.UserName ?? string.Empty, u.Role, u.IsActive, u.MustChangePassword, u.CreatedAt);
}