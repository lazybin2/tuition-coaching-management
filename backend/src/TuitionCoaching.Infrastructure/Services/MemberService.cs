using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using TuitionCoaching.Application.Common;
using TuitionCoaching.Application.Common.Interfaces;
using TuitionCoaching.Application.Members;
using TuitionCoaching.Domain.Entities;
using TuitionCoaching.Domain.Enums;
using TuitionCoaching.Infrastructure.Identity;
using TuitionCoaching.Infrastructure.Persistence;

namespace TuitionCoaching.Infrastructure.Services;

public class MemberService : IMemberService
{
    private readonly UserManager<ApplicationUser> _users;
    private readonly AppDbContext _db;
    private readonly ICurrentUserService _currentUser;

    public MemberService(UserManager<ApplicationUser> users, AppDbContext db, ICurrentUserService currentUser)
    {
        _users = users;
        _db = db;
        _currentUser = currentUser;
    }

    public async Task<Result<PagedResult<MemberDto>>> ListAsync(MemberListQuery query, CancellationToken ct)
    {
        if (_currentUser.OrganizationId is not { } orgId) return Failures.Forbidden<PagedResult<MemberDto>>();

        var (page, pageSize) = QueryHelpers.NormalizePaging(query.Page, query.PageSize);

        // Memberships are NOT covered by the tenant filter, so the organization is filtered here
        var q = _db.Memberships.AsNoTracking().Where(m => m.OrganizationId == orgId);

        if (query.Role is { } role) q = q.Where(m => m.Role == role);
        if (query.IsActive is { } active) q = q.Where(m => m.IsActive == active);

        var total = await q.CountAsync(ct);

        var rows = await q
            .Join(_db.Users, m => m.UserId, u => u.Id,
                (m, u) => new { m.Id, m.UserId, u.Name, u.Email, m.Role, m.IsActive, m.CreatedAt })
            .OrderBy(x => x.Name).ThenBy(x => x.Id)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .ToListAsync(ct);

        var items = rows
            .Select(r => new MemberDto(r.Id, r.UserId, r.Name, r.Email ?? string.Empty, r.Role, r.IsActive, r.CreatedAt))
            .ToList();

        return Result<PagedResult<MemberDto>>.Success(new PagedResult<MemberDto>(items, page, pageSize, total));
    }

    public async Task<Result<MemberSearchResult>> SearchAsync(string email, CancellationToken ct)
    {
        if (_currentUser.OrganizationId is not { } orgId) return Failures.Forbidden<MemberSearchResult>();

        var user = await FindAddableUserAsync(email);
        if (user is null) return Failures.NotFound<MemberSearchResult>("User");

        var already = await _db.Memberships.AsNoTracking()
            .AnyAsync(m => m.UserId == user.Id && m.OrganizationId == orgId && m.IsActive, ct);

        return Result<MemberSearchResult>.Success(
            new MemberSearchResult(user.Id, user.Name, user.PhotoUrl, user.AccountType, already));
    }

    public async Task<Result<MemberDto>> AddAsync(AddMemberRequest request, CancellationToken ct)
    {
        if (_currentUser.OrganizationId is not { } orgId) return Failures.Forbidden<MemberDto>();

        var user = await FindAddableUserAsync(request.Email);
        if (user is null) return Failures.NotFound<MemberDto>("User");

        var membership = await _db.Memberships
            .FirstOrDefaultAsync(m => m.UserId == user.Id && m.OrganizationId == orgId, ct);

        if (membership is not null)
        {
            if (membership.IsActive) return Failures.Conflict<MemberDto>("This person is already a member.");

            // Returning member: reuse the old row so the unique index stays clean
            membership.IsActive = true;
            membership.Role = request.Role;
        }
        else
        {
            membership = new Membership { UserId = user.Id, OrganizationId = orgId, Role = request.Role };
            _db.Memberships.Add(membership);
        }

        try
        {
            await _db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // A parallel request added the same person
            return Failures.Conflict<MemberDto>("This person is already a member.");
        }

        return await GetDtoAsync(membership.Id, orgId, ct);
    }

    public async Task<Result<MemberDto>> UpdateAsync(Guid membershipId, UpdateMemberRequest request, CancellationToken ct)
    {
        if (_currentUser.OrganizationId is not { } orgId) return Failures.Forbidden<MemberDto>();

        var membership = await _db.Memberships
            .FirstOrDefaultAsync(m => m.Id == membershipId && m.OrganizationId == orgId, ct);

        if (membership is null) return Failures.NotFound<MemberDto>("Member");
        if (membership.Role == UserRole.Owner) return Failures.Forbidden<MemberDto>("The owner cannot be changed.");

        var wasActive = membership.IsActive;
        membership.Role = request.Role;
        membership.IsActive = request.IsActive;
        await _db.SaveChangesAsync(ct);

        // Removed from this workspace: close their sessions here (the access token ends within minutes)
        if (wasActive && !request.IsActive)
        {
            var now = DateTime.UtcNow;
            await _db.RefreshTokens
                .Where(t => t.UserId == membership.UserId && t.OrganizationId == orgId && t.RevokedAt == null)
                .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAt, now), ct);
        }

        return await GetDtoAsync(membership.Id, orgId, ct);
    }

    // Only verified, active professional accounts can be found or added. Anything else looks "not found".
    private async Task<ApplicationUser?> FindAddableUserAsync(string? email)
    {
        var user = await _users.FindByEmailAsync(EmailHelper.Normalize(email));

        if (user is null || !user.IsActive || !user.EmailConfirmed) return null;
        if (user.AccountType is not (AccountType.Teacher or AccountType.CoachingOwner)) return null;

        return user;
    }

    private async Task<Result<MemberDto>> GetDtoAsync(Guid membershipId, Guid orgId, CancellationToken ct)
    {
        var row = await _db.Memberships.AsNoTracking()
            .Where(m => m.Id == membershipId && m.OrganizationId == orgId)
            .Join(_db.Users, m => m.UserId, u => u.Id,
                (m, u) => new { m.Id, m.UserId, u.Name, u.Email, m.Role, m.IsActive, m.CreatedAt })
            .FirstOrDefaultAsync(ct);

        return row is null
            ? Failures.NotFound<MemberDto>("Member")
            : Result<MemberDto>.Success(new MemberDto(
                row.Id, row.UserId, row.Name, row.Email ?? string.Empty, row.Role, row.IsActive, row.CreatedAt));
    }
}