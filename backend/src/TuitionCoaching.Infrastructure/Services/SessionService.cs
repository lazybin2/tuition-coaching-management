using Microsoft.EntityFrameworkCore;
using TuitionCoaching.Application.Common;
using TuitionCoaching.Application.Common.Interfaces;
using TuitionCoaching.Application.Sessions;
using TuitionCoaching.Domain.Entities;
using TuitionCoaching.Domain.Enums;
using TuitionCoaching.Infrastructure.Persistence;

namespace TuitionCoaching.Infrastructure.Services;

public class SessionService : ISessionService
{
    private readonly AppDbContext _db;
    private readonly ICurrentUserService _currentUser;

    public SessionService(AppDbContext db, ICurrentUserService currentUser)
    {
        _db = db;
        _currentUser = currentUser;
    }

    private bool IsTeacher => _currentUser.Role == nameof(UserRole.Teacher);

    // Tenant filter is automatic. Teachers see only sessions of their own batches.
    private IQueryable<ClassSession> Scoped()
    {
        var q = _db.ClassSessions.AsQueryable();

        if (IsTeacher)
        {
            if (_currentUser.UserId is not { } uid) return q.Where(_ => false);
            q = q.Where(s => s.Batch.TeacherId == uid);
        }

        return q;
    }

    private IQueryable<Batch> ScopedBatches()
    {
        var q = _db.Batches.AsQueryable();

        if (IsTeacher)
        {
            if (_currentUser.UserId is not { } uid) return q.Where(_ => false);
            q = q.Where(b => b.TeacherId == uid);
        }

        return q;
    }

    public async Task<Result<PagedResult<SessionDto>>> ListByBatchAsync(
        Guid batchId, SessionListQuery query, CancellationToken ct)
    {
        var (page, pageSize) = QueryHelpers.NormalizePaging(query.Page, query.PageSize);

        if (!await ScopedBatches().AsNoTracking().AnyAsync(b => b.Id == batchId, ct))
            return Failures.NotFound<PagedResult<SessionDto>>("Batch");

        var q = Scoped().AsNoTracking().Where(s => s.BatchId == batchId);
        if (query.From is { } from) q = q.Where(s => s.Date >= from);
        if (query.To is { } to) q = q.Where(s => s.Date <= to);

        var total = await q.CountAsync(ct);

        var items = await q
            .OrderByDescending(s => s.Date).ThenByDescending(s => s.CreatedAt)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(s => new SessionDto(
                s.Id, s.BatchId, s.Batch.Name, s.Date, s.Topic, s.Homework, s.Note, s.TakenBy,
                s.Attendances.Count(a => a.Status == AttendanceStatus.Present),
                s.Attendances.Count(a => a.Status == AttendanceStatus.Absent),
                s.Attendances.Count(a => a.Status == AttendanceStatus.Late)))
            .ToListAsync(ct);

        return Result<PagedResult<SessionDto>>.Success(new PagedResult<SessionDto>(items, page, pageSize, total));
    }

    public async Task<Result<SessionDto>> GetAsync(Guid id, CancellationToken ct)
    {
        var dto = await ProjectAsync(id, ct);
        return dto is null ? Failures.NotFound<SessionDto>("Class session") : Result<SessionDto>.Success(dto);
    }

    public async Task<Result<SessionDto>> CreateAsync(Guid batchId, SessionRequest request, CancellationToken ct)
    {
        var batch = await ScopedBatches().AsNoTracking()
            .Where(b => b.Id == batchId)
            .Select(b => new { b.Id, b.IsActive })
            .FirstOrDefaultAsync(ct);

        if (batch is null) return Failures.NotFound<SessionDto>("Batch");
        if (!batch.IsActive) return Failures.Validation<SessionDto>("Batch is not active.");

        // Classes cannot be logged for a future date
        var today = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(6)); // Bangladesh time (UTC+6)
        if (request.Date > today)
            return Failures.Validation<SessionDto>("Class date cannot be in the future.");
        
        if (await _db.ClassHolidays.AnyAsync(
                h => h.Date == request.Date && (h.BatchId == null || h.BatchId == batchId), ct))
            return Failures.Validation<SessionDto>("This date is a holiday, or the class of this batch is cancelled.");

        var session = new ClassSession
        {
            BatchId = batchId,
            Date = request.Date,
            Topic = request.Topic.Trim(),
            Homework = string.IsNullOrWhiteSpace(request.Homework) ? null : request.Homework.Trim(),
            Note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim(),
            TakenBy = _currentUser.UserId
        };

        _db.ClassSessions.Add(session);
        await _db.SaveChangesAsync(ct);

        return await GetAsync(session.Id, ct);
    }

    public async Task<Result<SessionDto>> UpdateAsync(Guid id, SessionRequest request, CancellationToken ct)
    {
        var session = await Scoped().FirstOrDefaultAsync(s => s.Id == id, ct);
        if (session is null) return Failures.NotFound<SessionDto>("Class session");

        var today = DateOnly.FromDateTime(DateTime.UtcNow.AddHours(6));
        if (request.Date > today)
            return Failures.Validation<SessionDto>("Class date cannot be in the future.");

        session.Date = request.Date;
        session.Topic = request.Topic.Trim();
        session.Homework = string.IsNullOrWhiteSpace(request.Homework) ? null : request.Homework.Trim();
        session.Note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim();

        await _db.SaveChangesAsync(ct);
        return await GetAsync(id, ct);
    }

    private Task<SessionDto?> ProjectAsync(Guid id, CancellationToken ct)
        => Scoped().AsNoTracking()
            .Where(s => s.Id == id)
            .Select(s => new SessionDto(
                s.Id, s.BatchId, s.Batch.Name, s.Date, s.Topic, s.Homework, s.Note, s.TakenBy,
                s.Attendances.Count(a => a.Status == AttendanceStatus.Present),
                s.Attendances.Count(a => a.Status == AttendanceStatus.Absent),
                s.Attendances.Count(a => a.Status == AttendanceStatus.Late)))
            .FirstOrDefaultAsync(ct);
}