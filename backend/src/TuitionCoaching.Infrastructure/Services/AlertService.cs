using Microsoft.EntityFrameworkCore;
using TuitionCoaching.Application.Alerts;
using TuitionCoaching.Application.Common;
using TuitionCoaching.Application.Common.Interfaces;
using TuitionCoaching.Domain.Enums;
using TuitionCoaching.Infrastructure.Persistence;

namespace TuitionCoaching.Infrastructure.Services;

public class AlertService : IAlertService
{
    private const int MaxLookbackSessions = 10;

    private readonly AppDbContext _db;
    private readonly ICurrentUserService _currentUser;

    public AlertService(AppDbContext db, ICurrentUserService currentUser)
    {
        _db = db;
        _currentUser = currentUser;
    }

    public async Task<Result<IReadOnlyList<AbsenceAlert>>> GetAbsenceAlertsAsync(int threshold, CancellationToken ct)
    {
        threshold = Math.Clamp(threshold, 2, 10);

        var batchQuery = _db.Batches.AsNoTracking().Where(b => b.IsActive);
        if (_currentUser.Role == nameof(UserRole.Teacher))
        {
            if (_currentUser.UserId is not { } uid)
                return Failures.Forbidden<IReadOnlyList<AbsenceAlert>>();
            batchQuery = batchQuery.Where(b => b.TeacherId == uid);
        }

        var batches = await batchQuery.Select(b => new { b.Id, b.Name }).ToListAsync(ct);
        if (batches.Count == 0)
            return Result<IReadOnlyList<AbsenceAlert>>.Success(Array.Empty<AbsenceAlert>());

        var batchIds = batches.Select(b => b.Id).ToList();

        // The last N sessions of every batch, fetched in ONE query using a window function
        // (ROW_NUMBER per batch), so the cost does not grow with the number of batches.
        var recentSessions = await _db.ClassSessions.AsNoTracking()
            .Where(s => batchIds.Contains(s.BatchId))
            .Select(s => new
            {
                s.Id,
                s.BatchId,
                s.Date,
                Rank = _db.ClassSessions.Count(x =>
                    x.BatchId == s.BatchId &&
                    (x.Date > s.Date || (x.Date == s.Date && x.CreatedAt > s.CreatedAt)))
            })
            .Where(x => x.Rank < MaxLookbackSessions)
            .ToListAsync(ct);

        var sessionIds = recentSessions.Select(s => s.Id).ToList();
        if (sessionIds.Count == 0)
            return Result<IReadOnlyList<AbsenceAlert>>.Success(Array.Empty<AbsenceAlert>());

        var records = await _db.Attendances.AsNoTracking()
            .Where(a => sessionIds.Contains(a.ClassSessionId))
            .Select(a => new { a.ClassSessionId, a.StudentId, a.Status })
            .ToListAsync(ct);

        var statusLookup = records.ToDictionary(r => (r.ClassSessionId, r.StudentId), r => r.Status);

        var enrollments = await _db.Enrollments.AsNoTracking()
            .Where(e => batchIds.Contains(e.BatchId) && e.IsActive && e.Student.IsActive)
            .Select(e => new { e.BatchId, e.StudentId, StudentName = e.Student.Name })
            .ToListAsync(ct);

        var alerts = new List<AbsenceAlert>();

        foreach (var batch in batches)
        {
            var sessions = recentSessions
                .Where(s => s.BatchId == batch.Id)
                .OrderByDescending(s => s.Date)
                .ToList();

            if (sessions.Count < threshold) continue;

            foreach (var enrollment in enrollments.Where(e => e.BatchId == batch.Id))
            {
                var streak = 0;
                DateOnly lastAbsent = default;

                foreach (var session in sessions)
                {
                    // Not marked at all breaks the streak: only real "Absent" counts
                    if (statusLookup.TryGetValue((session.Id, enrollment.StudentId), out var status)
                        && status == AttendanceStatus.Absent)
                    {
                        if (streak == 0) lastAbsent = session.Date;
                        streak++;
                    }
                    else break;
                }

                if (streak >= threshold)
                {
                    alerts.Add(new AbsenceAlert(
                        enrollment.StudentId, enrollment.StudentName,
                        batch.Id, batch.Name, streak, lastAbsent));
                }
            }
        }

        IReadOnlyList<AbsenceAlert> result = alerts
            .OrderByDescending(a => a.ConsecutiveAbsences)
            .ThenBy(a => a.StudentName)
            .ToList();

        return Result<IReadOnlyList<AbsenceAlert>>.Success(result);
    }
}