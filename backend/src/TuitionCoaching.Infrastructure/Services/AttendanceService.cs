using Microsoft.EntityFrameworkCore;
using TuitionCoaching.Application.Attendance;
using TuitionCoaching.Application.Common;
using TuitionCoaching.Application.Common.Interfaces;
using TuitionCoaching.Domain.Entities;
using TuitionCoaching.Domain.Enums;
using TuitionCoaching.Infrastructure.Persistence;

namespace TuitionCoaching.Infrastructure.Services;

public class AttendanceService : IAttendanceService
{
    private readonly AppDbContext _db;
    private readonly ICurrentUserService _currentUser;

    public AttendanceService(AppDbContext db, ICurrentUserService currentUser)
    {
        _db = db;
        _currentUser = currentUser;
    }

    private bool IsTeacher => _currentUser.Role == nameof(UserRole.Teacher);

    private IQueryable<ClassSession> ScopedSessions()
    {
        var q = _db.ClassSessions.AsQueryable();

        if (IsTeacher)
        {
            if (_currentUser.UserId is not { } uid) return q.Where(_ => false);
            q = q.Where(s => s.Batch.TeacherId == uid);
        }

        return q;
    }

    public async Task<Result<AttendanceSheet>> GetSheetAsync(Guid sessionId, CancellationToken ct)
    {
        var sheet = await BuildSheetAsync(sessionId, ct);
        return sheet is null ? Failures.NotFound<AttendanceSheet>("Class session") : Result<AttendanceSheet>.Success(sheet);
    }

    public async Task<Result<AttendanceSheet>> MarkAsync(
        Guid sessionId, MarkAttendanceRequest request, CancellationToken ct)
    {
        var session = await ScopedSessions().AsNoTracking()
            .Where(s => s.Id == sessionId)
            .Select(s => new { s.Id, s.BatchId, s.Date })
            .FirstOrDefaultAsync(ct);

        if (session is null) return Failures.NotFound<AttendanceSheet>("Class session");

        // Only students who are actively enrolled in this batch can be marked
        var enrolled = await _db.Enrollments.AsNoTracking()
            .Where(e => e.BatchId == session.BatchId && e.IsActive)
            .Select(e => e.StudentId)
            .ToListAsync(ct);

        var enrolledSet = enrolled.ToHashSet();
        var invalid = request.Marks.Where(m => !enrolledSet.Contains(m.StudentId)).ToList();
        if (invalid.Count > 0)
            return Failures.Validation<AttendanceSheet>(
                $"{invalid.Count} student(s) are not actively enrolled in this batch.");

        var ids = request.Marks.Select(m => m.StudentId).ToList();

        // One query loads all existing records, no query per student
        var existing = await _db.Attendances
            .Where(a => a.ClassSessionId == sessionId && ids.Contains(a.StudentId))
            .ToDictionaryAsync(a => a.StudentId, ct);

        foreach (var mark in request.Marks)
        {
            if (existing.TryGetValue(mark.StudentId, out var record))
            {
                record.Status = mark.Status;
            }
            else
            {
                _db.Attendances.Add(new Attendance
                {
                    ClassSessionId = sessionId,
                    StudentId = mark.StudentId,
                    Status = mark.Status
                });
            }
        }

        try
        {
            await _db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // A parallel request inserted the same (session, student) row
            return Failures.Conflict<AttendanceSheet>("Attendance was changed by another request. Please try again.");
        }

        var sheet = await BuildSheetAsync(sessionId, ct);
        return sheet is null ? Failures.NotFound<AttendanceSheet>("Class session") : Result<AttendanceSheet>.Success(sheet);
    }

    // Roster = every active enrollment of the batch, with the saved status (or null)
    private async Task<AttendanceSheet?> BuildSheetAsync(Guid sessionId, CancellationToken ct)
    {
        var session = await ScopedSessions().AsNoTracking()
            .Where(s => s.Id == sessionId)
            .Select(s => new { s.Id, s.BatchId, BatchName = s.Batch.Name, s.Date, s.Topic })
            .FirstOrDefaultAsync(ct);

        if (session is null) return null;

        var rows = await _db.Enrollments.AsNoTracking()
            .Where(e => e.BatchId == session.BatchId && e.IsActive)
            .OrderBy(e => e.Student.Name).ThenBy(e => e.StudentId)
            .Select(e => new AttendanceRow(
                e.StudentId,
                e.Student.Name,
                _db.Attendances
                    .Where(a => a.ClassSessionId == sessionId && a.StudentId == e.StudentId)
                    .Select(a => (AttendanceStatus?)a.Status)
                    .FirstOrDefault()))
            .ToListAsync(ct);

        return new AttendanceSheet(session.Id, session.BatchId, session.BatchName, session.Date, session.Topic, rows);
    }
}