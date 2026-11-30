using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using TuitionCoaching.Application.Batches;
using TuitionCoaching.Application.Common;
using TuitionCoaching.Application.Common.Interfaces;
using TuitionCoaching.Domain.Entities;
using TuitionCoaching.Domain.Enums;
using TuitionCoaching.Infrastructure.Persistence;

namespace TuitionCoaching.Infrastructure.Services;

public class BatchService : IBatchService
{
    private static readonly Expression<Func<Batch, BatchDto>> ToDto = b => new BatchDto(
        b.Id, b.Name, b.Subject, b.ClassName, b.TeacherId, null, b.Days,
        b.StartTime, b.EndTime, b.MonthlyFee, b.IsActive,
        b.Enrollments.Count(e => e.IsActive));

    private readonly AppDbContext _db;
    private readonly ICurrentUserService _currentUser;

    public BatchService(AppDbContext db, ICurrentUserService currentUser)
    {
        _db = db;
        _currentUser = currentUser;
    }

    private bool IsTeacher => _currentUser.Role == nameof(UserRole.Teacher);

    // Teachers see and change only their own batches
    private IQueryable<Batch> Scoped()
    {
        var q = _db.Batches.AsQueryable();

        if (IsTeacher)
        {
            if (_currentUser.UserId is not { } uid) return q.Where(_ => false);
            q = q.Where(b => b.TeacherId == uid);
        }

        return q;
    }

    public async Task<Result<PagedResult<BatchDto>>> ListAsync(BatchListQuery query, CancellationToken ct)
    {
        var (page, pageSize) = QueryHelpers.NormalizePaging(query.Page, query.PageSize);
        var q = Scoped().AsNoTracking();

        if (!string.IsNullOrWhiteSpace(query.Q))
        {
            var pattern = $"%{QueryHelpers.EscapeLike(query.Q.Trim())}%";
            q = q.Where(b => EF.Functions.ILike(b.Name, pattern) || EF.Functions.ILike(b.Subject, pattern));
        }

        if (!string.IsNullOrWhiteSpace(query.ClassName))
        {
            var className = query.ClassName.Trim();
            q = q.Where(b => b.ClassName == className);
        }

        if (query.IsActive is { } active) q = q.Where(b => b.IsActive == active);

        var total = await q.CountAsync(ct);

        var items = await q
            .OrderBy(b => b.Name).ThenBy(b => b.Id)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(ToDto)
            .ToListAsync(ct);

        items = await AttachTeacherNamesAsync(items, ct);

        return Result<PagedResult<BatchDto>>.Success(new PagedResult<BatchDto>(items, page, pageSize, total));
    }

    public async Task<Result<BatchDto>> GetAsync(Guid id, CancellationToken ct)
    {
        var dto = await Scoped().AsNoTracking().Where(b => b.Id == id).Select(ToDto).FirstOrDefaultAsync(ct);
        if (dto is null) return Failures.NotFound<BatchDto>("Batch");

        var withTeacher = await AttachTeacherNamesAsync(new List<BatchDto> { dto }, ct);
        return Result<BatchDto>.Success(withTeacher[0]);
    }

    public async Task<Result<BatchDto>> CreateAsync(BatchRequest request, CancellationToken ct)
    {
        if (_currentUser.OrganizationId is not { } orgId) return Failures.Forbidden<BatchDto>();

        var teacher = await ResolveTeacherAsync(orgId, request.TeacherId, ct);
        if (teacher.Error is not null) return Failures.Validation<BatchDto>(teacher.Error);

        DaysHelper.TryNormalize(request.Days, out var days);

        var batch = new Batch
        {
            Name = request.Name.Trim(),
            Subject = request.Subject.Trim(),
            ClassName = request.ClassName.Trim(),
            TeacherId = teacher.TeacherId,
            Days = days,
            StartTime = request.StartTime,
            EndTime = request.EndTime,
            MonthlyFee = request.MonthlyFee
        };

        _db.Batches.Add(batch);
        await _db.SaveChangesAsync(ct);

        return await GetAsync(batch.Id, ct);
    }

    public async Task<Result<BatchDto>> UpdateAsync(Guid id, BatchRequest request, CancellationToken ct)
    {
        if (_currentUser.OrganizationId is not { } orgId) return Failures.Forbidden<BatchDto>();

        var batch = await Scoped().FirstOrDefaultAsync(b => b.Id == id, ct);
        if (batch is null) return Failures.NotFound<BatchDto>("Batch");

        var teacher = await ResolveTeacherAsync(orgId, request.TeacherId, ct);
        if (teacher.Error is not null) return Failures.Validation<BatchDto>(teacher.Error);

        DaysHelper.TryNormalize(request.Days, out var days);

        batch.Name = request.Name.Trim();
        batch.Subject = request.Subject.Trim();
        batch.ClassName = request.ClassName.Trim();
        batch.TeacherId = teacher.TeacherId;
        batch.Days = days;
        batch.StartTime = request.StartTime;
        batch.EndTime = request.EndTime;
        batch.MonthlyFee = request.MonthlyFee; // already generated fees keep their own amount

        await _db.SaveChangesAsync(ct);
        return await GetAsync(batch.Id, ct);
    }

    public async Task<Result<BatchDto>> SetActiveAsync(Guid id, bool isActive, CancellationToken ct)
    {
        var batch = await Scoped().FirstOrDefaultAsync(b => b.Id == id, ct);
        if (batch is null) return Failures.NotFound<BatchDto>("Batch");

        batch.IsActive = isActive;
        await _db.SaveChangesAsync(ct);
        return await GetAsync(batch.Id, ct);
    }

    // ---------- Helpers ----------

    private sealed record TeacherResolution(Guid? TeacherId, string? Error);

    // Rules:
    // - A teacher always owns the batch they create.
    // - In tuition mode the owner is the teacher.
    // - In coaching mode the owner may pick any active teacher (or the owner) of the same organization.
    private async Task<TeacherResolution> ResolveTeacherAsync(Guid orgId, Guid? requested, CancellationToken ct)
    {
        if (IsTeacher) return new TeacherResolution(_currentUser.UserId, null);

        var orgType = await _db.Organizations.AsNoTracking()
            .Where(o => o.Id == orgId)
            .Select(o => (OrganizationType?)o.Type)
            .FirstOrDefaultAsync(ct);

        if (orgType == OrganizationType.Tuition) return new TeacherResolution(_currentUser.UserId, null);

        if (requested is null) return new TeacherResolution(null, null);

                var valid = await _db.Memberships.AsNoTracking().AnyAsync(m =>
            m.UserId == requested && m.OrganizationId == orgId && m.IsActive &&
            (m.Role == UserRole.Teacher || m.Role == UserRole.Owner), ct);

        return valid
            ? new TeacherResolution(requested, null)
            : new TeacherResolution(null, "Selected teacher was not found in your institution.");
    }

    // One query for all teacher names instead of one query per row
    private async Task<List<BatchDto>> AttachTeacherNamesAsync(List<BatchDto> items, CancellationToken ct)
    {
        var ids = items.Where(i => i.TeacherId.HasValue).Select(i => i.TeacherId!.Value).Distinct().ToList();
        if (ids.Count == 0) return items;

        var names = await _db.Users.AsNoTracking()
            .Where(u => ids.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => u.Name, ct);

        return items
            .Select(i => i.TeacherId is { } t && names.TryGetValue(t, out var name) ? i with { TeacherName = name } : i)
            .ToList();
    }
}