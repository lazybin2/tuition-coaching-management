using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TuitionCoaching.Application.Coaching;
using TuitionCoaching.Application.Common;
using TuitionCoaching.Application.Common.Interfaces;
using TuitionCoaching.Infrastructure.Persistence;

namespace TuitionCoaching.Infrastructure.Services;

public class AuditService : IAuditService
{
    private readonly AppDbContext _db;
    private readonly ICurrentUserService _currentUser;

    public AuditService(AppDbContext db, ICurrentUserService currentUser)
    {
        _db = db;
        _currentUser = currentUser;
    }

    public IReadOnlyList<string> EntityTypes() => AppDbContext.AuditedTypeNames;

    public async Task<Result<PagedResult<AuditLogDto>>> ListAsync(AuditQuery query, CancellationToken ct)
    {
        if (_currentUser.OrganizationId is not { } orgId) return Failures.Forbidden<PagedResult<AuditLogDto>>();

        var (page, pageSize) = QueryHelpers.NormalizePaging(query.Page, query.PageSize);

        // The audit log is NOT covered by the tenant filter, so the workspace is filtered here
        var q = _db.AuditLogs.AsNoTracking().Where(a => a.OrganizationId == orgId);

        if (!string.IsNullOrWhiteSpace(query.EntityType))
        {
            var type = query.EntityType.Trim();
            q = q.Where(a => a.EntityType == type);
        }

        if (query.EntityId is { } entityId) q = q.Where(a => a.EntityId == entityId);
        if (query.UserId is { } userId) q = q.Where(a => a.UserId == userId);

        // A Bangladesh day starts 6 hours before midnight UTC
        if (query.From is { } from)
        {
            var fromUtc = DateTime.SpecifyKind(from.ToDateTime(TimeOnly.MinValue).AddHours(-6), DateTimeKind.Utc);
            q = q.Where(a => a.CreatedAt >= fromUtc);
        }

        if (query.To is { } to)
        {
            var toUtc = DateTime.SpecifyKind(to.AddDays(1).ToDateTime(TimeOnly.MinValue).AddHours(-6), DateTimeKind.Utc);
            q = q.Where(a => a.CreatedAt < toUtc);
        }

        var total = await q.CountAsync(ct);

        var rows = await q
            .OrderByDescending(a => a.CreatedAt).ThenBy(a => a.Id)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(a => new
            {
                a.Id, a.CreatedAt, a.UserId,
                UserName = _db.Users.Where(u => u.Id == a.UserId).Select(u => u.Name).FirstOrDefault(),
                a.Role, a.Action, a.EntityType, a.EntityId, a.Changes
            })
            .ToListAsync(ct);

        var items = rows
            .Select(r => new AuditLogDto(
                r.Id, r.CreatedAt, r.UserId, r.UserName ?? "System", r.Role,
                r.Action, r.EntityType, r.EntityId, ParseChanges(r.Changes)))
            .ToList();

        return Result<PagedResult<AuditLogDto>>.Success(new PagedResult<AuditLogDto>(items, page, pageSize, total));
    }

    private static JsonElement ParseChanges(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.Clone();
        }
        catch (JsonException)
        {
            using var doc = JsonDocument.Parse("{}");
            return doc.RootElement.Clone();
        }
    }
}