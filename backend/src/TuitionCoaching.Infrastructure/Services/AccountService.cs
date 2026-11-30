using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using TuitionCoaching.Application.Accounts;
using TuitionCoaching.Application.Common;
using TuitionCoaching.Application.Common.Interfaces;
using TuitionCoaching.Domain.Entities;
using TuitionCoaching.Domain.Enums;
using TuitionCoaching.Infrastructure.Identity;
using TuitionCoaching.Infrastructure.Persistence;

namespace TuitionCoaching.Infrastructure.Services;

public class AccountService : IAccountService
{
    private const int MaxOwnedWorkspaces = 5;

    private readonly UserManager<ApplicationUser> _users;
    private readonly AppDbContext _db;
    private readonly ICurrentUserService _currentUser;

    public AccountService(UserManager<ApplicationUser> users, AppDbContext db, ICurrentUserService currentUser)
    {
        _users = users;
        _db = db;
        _currentUser = currentUser;
    }

    private async Task<ApplicationUser?> CurrentAsync()
    {
        if (_currentUser.UserId is not { } id) return null;

        var user = await _users.FindByIdAsync(id.ToString());
        return user is { IsActive: true } ? user : null;
    }

    public async Task<Result<ProfileDto>> GetProfileAsync(CancellationToken ct)
    {
        var user = await CurrentAsync();
        return user is null ? Failures.Forbidden<ProfileDto>() : Result<ProfileDto>.Success(ToProfile(user));
    }

    public async Task<Result<ProfileDto>> UpdateProfileAsync(UpdateProfileRequest request, CancellationToken ct)
    {
        var user = await CurrentAsync();
        if (user is null) return Failures.Forbidden<ProfileDto>();

        user.Name = request.Name.Trim();
        user.PhoneNumber = string.IsNullOrWhiteSpace(request.Phone) ? null : PhoneHelper.Normalize(request.Phone);
        user.Address = string.IsNullOrWhiteSpace(request.Address) ? null : request.Address.Trim();
        user.DateOfBirth = request.DateOfBirth;

        var update = await _users.UpdateAsync(user);
        return update.Succeeded
            ? Result<ProfileDto>.Success(ToProfile(user))
            : Failures.Validation<ProfileDto>(string.Join(" ", update.Errors.Select(e => e.Description)));
    }

    public async Task<Result<ProfileDto>> SelectRoleAsync(SelectRoleRequest request, CancellationToken ct)
    {
        var user = await CurrentAsync();
        if (user is null) return Failures.Forbidden<ProfileDto>();

        var type = request.AccountType;

        // Atomic: only the first request can set the role, a second one changes nothing
        var updated = await _db.Users
            .Where(u => u.Id == user.Id && u.AccountType == null)
            .ExecuteUpdateAsync(s => s.SetProperty(u => u.AccountType, (AccountType?)type), ct);

        if (updated == 0) return Failures.Conflict<ProfileDto>("Your role is already selected.");

        return Result<ProfileDto>.Success(ToProfile(user) with { AccountType = type });
    }

    public async Task<Result<IReadOnlyList<WorkspaceDto>>> ListWorkspacesAsync(CancellationToken ct)
    {
        if (_currentUser.UserId is not { } userId) return Failures.Forbidden<IReadOnlyList<WorkspaceDto>>();

        var rows = await _db.Memberships.AsNoTracking()
            .Where(m => m.UserId == userId && m.IsActive)
            .Join(_db.Organizations.Where(o => o.IsActive), m => m.OrganizationId, o => o.Id,
                (m, o) => new { o.Id, o.Name, o.Type, m.Role, m.CreatedAt })
            .OrderBy(x => x.CreatedAt)
            .ToListAsync(ct);

        IReadOnlyList<WorkspaceDto> items = rows
            .Select(r => new WorkspaceDto(r.Id, r.Name, r.Type, r.Role))
            .ToList();

        return Result<IReadOnlyList<WorkspaceDto>>.Success(items);
    }

    public async Task<Result<WorkspaceDto>> CreateWorkspaceAsync(CreateWorkspaceRequest request, CancellationToken ct)
    {
        var user = await CurrentAsync();
        if (user is null) return Failures.Forbidden<WorkspaceDto>();

        if (!user.EmailConfirmed)
            return Failures.Forbidden<WorkspaceDto>("Please verify your email first.");

        if (user.AccountType is not (AccountType.Teacher or AccountType.CoachingOwner))
            return Failures.Forbidden<WorkspaceDto>("Only a Teacher or a Coaching Owner can create a workspace.");

        if (user.AccountType == AccountType.CoachingOwner && request.Type != OrganizationType.Coaching)
            return Failures.Validation<WorkspaceDto>("A Coaching Owner can create only a Coaching workspace.");

        var owned = await _db.Memberships.CountAsync(
            m => m.UserId == user.Id && m.Role == UserRole.Owner && m.IsActive, ct);

        if (owned >= MaxOwnedWorkspaces)
            return Failures.Validation<WorkspaceDto>($"You can own at most {MaxOwnedWorkspaces} workspaces.");

        var organization = new Organization
        {
            Name = request.Name.Trim(),
            Type = request.Type,
            Phone = string.IsNullOrWhiteSpace(request.Phone)
                ? user.PhoneNumber ?? string.Empty
                : PhoneHelper.Normalize(request.Phone),
            Address = string.IsNullOrWhiteSpace(request.Address) ? null : request.Address.Trim()
        };

        // One SaveChanges is one transaction: both rows are saved or neither
        _db.Organizations.Add(organization);
        _db.Memberships.Add(new Membership
        {
            UserId = user.Id,
            OrganizationId = organization.Id,
            Role = UserRole.Owner
        });
        await _db.SaveChangesAsync(ct);

        return Result<WorkspaceDto>.Success(
            new WorkspaceDto(organization.Id, organization.Name, organization.Type, UserRole.Owner));
    }

    private static ProfileDto ToProfile(ApplicationUser u) => new(
        u.Id, u.Email ?? string.Empty, u.EmailConfirmed, u.Name, u.PhoneNumber, u.Address,
        u.DateOfBirth, u.PhotoUrl, u.AccountType, u.IsPlatformAdmin);
}