using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using TuitionCoaching.Application.Common;
using TuitionCoaching.Application.Common.Interfaces;
using TuitionCoaching.Application.Exams;
using TuitionCoaching.Domain.Entities;
using TuitionCoaching.Domain.Enums;
using TuitionCoaching.Infrastructure.Engagement;
using TuitionCoaching.Infrastructure.Persistence;

namespace TuitionCoaching.Infrastructure.Services;

public class ExamScheduleService : IExamScheduleService
{
    private const int MaxItems = 200;
    private const int MaxRangeDays = 366;
    private const int PortalDays = 90;

    private sealed record SlotRow(
        Guid Id, Guid BatchId, string BatchName, string Title, string? Subject, DateOnly Date,
        TimeOnly? StartTime, int? DurationMinutes, string? Syllabus, string? Location,
        decimal TotalMarks, bool IsCancelled, bool HasResults);

    private sealed record Person(Guid Id, string Name, Guid OrganizationId);

    private static readonly Expression<Func<Exam, SlotRow>> ToRow = e => new SlotRow(
        e.Id, e.BatchId, e.Batch.Name, e.Title, e.Subject, e.Date, e.StartTime, e.DurationMinutes,
        e.Syllabus, e.Location, e.TotalMarks, e.IsCancelled, e.Results.Any());

    private readonly AppDbContext _db;
    private readonly ICurrentUserService _currentUser;
    private readonly ExamNotifier _notifier;

    public ExamScheduleService(AppDbContext db, ICurrentUserService currentUser, ExamNotifier notifier)
    {
        _db = db;
        _currentUser = currentUser;
        _notifier = notifier;
    }

    private bool IsTeacher => _currentUser.Role == nameof(UserRole.Teacher);

    // Tenant filter is automatic. A teacher sees only their own batches.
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

    private IQueryable<Exam> ScopedExams()
    {
        var q = _db.Exams.AsQueryable();

        if (IsTeacher)
        {
            if (_currentUser.UserId is not { } uid) return q.Where(_ => false);
            q = q.Where(e => e.Batch.TeacherId == uid);
        }

        return q;
    }

    // =====================================================================
    // Owner / Teacher
    // =====================================================================

    public async Task<Result<ExamSlotDto>> CreateAsync(Guid batchId, ScheduleExamRequest request, CancellationToken ct)
    {
        var batch = await ScopedBatches().AsNoTracking()
            .Where(b => b.Id == batchId)
            .Select(b => new { b.Id, b.IsActive, b.OrganizationId })
            .FirstOrDefaultAsync(ct);

        if (batch is null) return Failures.NotFound<ExamSlotDto>("Batch");
        if (!batch.IsActive) return Failures.Validation<ExamSlotDto>("Batch is not active.");

        var problem = CheckSlot(request.Date, request.StartTime);
        if (problem is not null) return Failures.Validation<ExamSlotDto>(problem);

        if (await OverlapsAsync(batchId, request.Date, request.StartTime, request.DurationMinutes, null, ct))
            return Failures.Conflict<ExamSlotDto>("Another exam of this batch is scheduled at an overlapping time.");

        var exam = new Exam
        {
            OrganizationId = batch.OrganizationId,
            BatchId = batchId,
            Title = request.Title.Trim(),
            Subject = Clean(request.Subject),
            Date = request.Date,
            StartTime = request.StartTime,
            DurationMinutes = request.DurationMinutes,
            TotalMarks = request.TotalMarks,
            Syllabus = Clean(request.Syllabus),
            Location = Clean(request.Location),
            ScheduleVersion = 1
        };

        // The exam and its messages are saved together or not at all
        await using var tx = await _db.Database.BeginTransactionAsync(ct);

        _db.Exams.Add(exam);
        await _db.SaveChangesAsync(ct);

        if (request.Notify)
        {
            await _notifier.NotifyAsync(exam.Id, ExamNoticeKind.Scheduled, null, ct);
            await _db.SaveChangesAsync(ct);
        }

        await tx.CommitAsync(ct);
        return await LoadAsync(exam.Id, ct);
    }

    public async Task<Result<ExamSlotDto>> UpdateAsync(Guid examId, UpdateExamScheduleRequest request, CancellationToken ct)
    {
        var exam = await ScopedExams().FirstOrDefaultAsync(e => e.Id == examId, ct);
        if (exam is null) return Failures.NotFound<ExamSlotDto>("Exam");

        if (exam.IsCancelled)
            return Failures.Validation<ExamSlotDto>("A cancelled exam cannot be changed. Schedule a new exam instead.");

        if (await _db.ExamResults.AnyAsync(r => r.ExamId == examId, ct))
            return Failures.Validation<ExamSlotDto>("Results are already entered, so the schedule cannot be changed.");

        var problem = CheckSlot(request.Date, request.StartTime);
        if (problem is not null) return Failures.Validation<ExamSlotDto>(problem);

        if (await OverlapsAsync(exam.BatchId, request.Date, request.StartTime, request.DurationMinutes, exam.Id, ct))
            return Failures.Conflict<ExamSlotDto>("Another exam of this batch is scheduled at an overlapping time.");

        var title = request.Title.Trim();
        var subject = Clean(request.Subject);
        var syllabus = Clean(request.Syllabus);
        var location = Clean(request.Location);

        var slotChanged = exam.Date != request.Date
                          || exam.StartTime != request.StartTime
                          || exam.DurationMinutes != request.DurationMinutes;

        var anyChanged = slotChanged || exam.Title != title || exam.Subject != subject
                         || exam.Syllabus != syllabus || exam.Location != location;

        // Nothing changed: no new version and no messages
        if (!anyChanged) return await LoadAsync(exam.Id, ct);

        exam.Title = title;
        exam.Subject = subject;
        exam.Date = request.Date;
        exam.StartTime = request.StartTime;
        exam.DurationMinutes = request.DurationMinutes;
        exam.Syllabus = syllabus;
        exam.Location = location;
        exam.ScheduleVersion++;

        // A new time means the reminders must be sent again
        if (slotChanged)
        {
            exam.DayReminderSentAt = null;
            exam.HourReminderSentAt = null;
        }

        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        await _db.SaveChangesAsync(ct);

        if (request.Notify)
        {
            await _notifier.NotifyAsync(exam.Id, ExamNoticeKind.Updated, null, ct);
            await _db.SaveChangesAsync(ct);
        }

        await tx.CommitAsync(ct);
        return await LoadAsync(exam.Id, ct);
    }

    public async Task<Result<ExamSlotDto>> CancelAsync(Guid examId, CancelExamRequest request, CancellationToken ct)
    {
        var exam = await ScopedExams().FirstOrDefaultAsync(e => e.Id == examId, ct);
        if (exam is null) return Failures.NotFound<ExamSlotDto>("Exam");

        if (exam.IsCancelled) return Failures.Conflict<ExamSlotDto>("This exam is already cancelled.");
        if (exam.Date < BdTime.Today) return Failures.Validation<ExamSlotDto>("A past exam cannot be cancelled.");

        if (await _db.ExamResults.AnyAsync(r => r.ExamId == examId, ct))
            return Failures.Validation<ExamSlotDto>("Results are already entered, so the exam cannot be cancelled.");

        exam.IsCancelled = true;
        exam.ScheduleVersion++;

        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        await _db.SaveChangesAsync(ct);

        if (request.Notify)
        {
            await _notifier.NotifyAsync(exam.Id, ExamNoticeKind.Cancelled, Clean(request.Reason), ct);
            await _db.SaveChangesAsync(ct);
        }

        await tx.CommitAsync(ct);
        return await LoadAsync(exam.Id, ct);
    }

    public Task<Result<ExamSlotDto>> GetAsync(Guid examId, CancellationToken ct)
        => LoadAsync(examId, ct);

    public async Task<Result<ExamCalendar>> ListAsync(ExamCalendarQuery query, CancellationToken ct)
    {
        var today = BdTime.Today;
        var from = query.From ?? today;
        var to = query.To ?? from.AddDays(60);

        if (to < from) return Failures.Validation<ExamCalendar>("The start date must be before the end date.");
        if (to.DayNumber - from.DayNumber > MaxRangeDays)
            return Failures.Validation<ExamCalendar>($"The range can be at most {MaxRangeDays} days.");

        var q = ScopedExams().AsNoTracking().Where(e => e.Date >= from && e.Date <= to);

        if (query.BatchId is { } batchId) q = q.Where(e => e.BatchId == batchId);
        if (!query.IncludeCancelled) q = q.Where(e => !e.IsCancelled);

        var rows = await q
            .OrderBy(e => e.Date).ThenBy(e => e.StartTime).ThenBy(e => e.Id)
            .Take(MaxItems)
            .Select(ToRow)
            .ToListAsync(ct);

        var now = DateTime.UtcNow;
        IReadOnlyList<ExamSlotDto> items = rows.Select(r => ToSlot(r, now, today)).ToList();

        return Result<ExamCalendar>.Success(new ExamCalendar(now, items));
    }

    // =====================================================================
    // Student / Guardian
    // =====================================================================

    // Students and guardians have no workspace in their token, so the tenant filter is bypassed
    // ON PURPOSE below. The rows are limited by the person's own connection instead.
    public async Task<Result<PortalExamCalendar>> GetStudentCalendarAsync(CancellationToken ct)
    {
        if (_currentUser.UserId is not { } userId) return Failures.Forbidden<PortalExamCalendar>();

        var people = await _db.Students.IgnoreQueryFilters().AsNoTracking()
            .Where(s => s.UserId == userId && s.IsActive)
            .Select(s => new Person(s.Id, s.Name, s.OrganizationId))
            .ToListAsync(ct);

        return Result<PortalExamCalendar>.Success(await BuildPortalAsync(people, ct));
    }

    public async Task<Result<PortalExamCalendar>> GetGuardianCalendarAsync(Guid? studentId, CancellationToken ct)
    {
        if (_currentUser.UserId is not { } userId) return Failures.Forbidden<PortalExamCalendar>();

        var people = await _db.StudentGuardians.IgnoreQueryFilters().AsNoTracking()
            .Where(g => g.GuardianUserId == userId && g.Student.IsActive
                        && (studentId == null || g.StudentId == studentId))
            .Select(g => new Person(g.StudentId, g.Student.Name, g.Student.OrganizationId))
            .ToListAsync(ct);

        // Not a linked child: answer "not found", never reveal that the student exists
        if (studentId is not null && people.Count == 0) return Failures.NotFound<PortalExamCalendar>("Student");

        return Result<PortalExamCalendar>.Success(await BuildPortalAsync(people, ct));
    }

    private async Task<PortalExamCalendar> BuildPortalAsync(List<Person> people, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var today = BdTime.Today;

        if (people.Count == 0)
            return new PortalExamCalendar(now, Array.Empty<PortalExamDto>());

        var ids = people.Select(p => p.Id).ToList();
        var last = today.AddDays(PortalDays);

        // One joined query for all children, not one query per child
        var rows = await (
                from en in _db.Enrollments.IgnoreQueryFilters().AsNoTracking()
                join x in _db.Exams.IgnoreQueryFilters().AsNoTracking() on en.BatchId equals x.BatchId
                where ids.Contains(en.StudentId) && en.IsActive && en.Batch.IsActive
                      && x.StartTime != null && x.Date >= today && x.Date <= last
                orderby x.Date, x.StartTime
                select new
                {
                    en.StudentId,
                    x.Id, x.BatchId, BatchName = x.Batch.Name, x.Title, x.Subject, x.Date, x.StartTime,
                    x.DurationMinutes, x.Syllabus, x.Location, x.TotalMarks, x.IsCancelled,
                    HasResults = x.Results.Any()
                })
            .Take(MaxItems)
            .ToListAsync(ct);

        var orgIds = people.Select(p => p.OrganizationId).Distinct().ToList();
        var institutions = await _db.Organizations.AsNoTracking()
            .Where(o => orgIds.Contains(o.Id))
            .ToDictionaryAsync(o => o.Id, o => o.Name, ct);

        var byId = people.ToDictionary(p => p.Id);

        IReadOnlyList<PortalExamDto> items = rows
            .Select(r =>
            {
                var person = byId[r.StudentId];

                var slot = ToSlot(new SlotRow(
                    r.Id, r.BatchId, r.BatchName, r.Title, r.Subject, r.Date, r.StartTime, r.DurationMinutes,
                    r.Syllabus, r.Location, r.TotalMarks, r.IsCancelled, r.HasResults), now, today);

                return new PortalExamDto(
                    person.Id, person.Name, institutions.GetValueOrDefault(person.OrganizationId, string.Empty), slot);
            })
            .ToList();

        return new PortalExamCalendar(now, items);
    }

    // =====================================================================
    // Helpers
    // =====================================================================

    private async Task<Result<ExamSlotDto>> LoadAsync(Guid examId, CancellationToken ct)
    {
        var row = await ScopedExams().AsNoTracking().Where(e => e.Id == examId).Select(ToRow).FirstOrDefaultAsync(ct);
        if (row is null) return Failures.NotFound<ExamSlotDto>("Exam");

        return Result<ExamSlotDto>.Success(ToSlot(row, DateTime.UtcNow, BdTime.Today));
    }

    // The exam start time must be in the future and within a year
    private static string? CheckSlot(DateOnly date, TimeOnly start)
    {
        var today = BdTime.Today;

        if (date < today || date > today.AddDays(MaxRangeDays))
            return "The exam date must be between today and one year from today.";

        if (ExamTime.ToUtc(date, start) <= DateTime.UtcNow)
            return "The exam start time must be in the future.";

        return null;
    }

    // Two exams of one batch cannot share a time
    private async Task<bool> OverlapsAsync(
        Guid batchId, DateOnly date, TimeOnly start, int duration, Guid? exceptId, CancellationToken ct)
    {
        var others = await _db.Exams.AsNoTracking()
            .Where(e => e.BatchId == batchId && e.Date == date && !e.IsCancelled && e.StartTime != null
                        && (exceptId == null || e.Id != exceptId))
            .Select(e => new { e.StartTime, e.DurationMinutes })
            .ToListAsync(ct);

        var s = start.Hour * 60 + start.Minute;
        var end = s + duration;

        return others.Any(o =>
        {
            var os = o.StartTime!.Value.Hour * 60 + o.StartTime!.Value.Minute;
            var oe = os + (o.DurationMinutes ?? 0);
            return s < oe && os < end;
        });
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static ExamSlotDto ToSlot(SlotRow r, DateTime nowUtc, DateOnly today)
    {
        DateTime? start = r.StartTime is { } t ? ExamTime.ToUtc(r.Date, t) : null;
        DateTime? end = start?.AddMinutes(r.DurationMinutes ?? 0);

        ExamPhase phase;

        if (r.IsCancelled) phase = ExamPhase.Cancelled;
        else if (start is { } s)
        {
            phase = nowUtc < s
                ? (r.Date == today ? ExamPhase.Today : ExamPhase.Upcoming)
                : end is { } e && nowUtc < e ? ExamPhase.Ongoing : ExamPhase.Finished;
        }
        else
        {
            phase = r.Date > today ? ExamPhase.Upcoming : r.Date == today ? ExamPhase.Today : ExamPhase.Finished;
        }

        long? seconds = start is { } st && nowUtc < st ? (long)(st - nowUtc).TotalSeconds : null;

        return new ExamSlotDto(
            r.Id, r.BatchId, r.BatchName, r.Title, r.Subject, r.Date, r.StartTime, r.DurationMinutes,
            start, end, seconds, phase, r.Syllabus, r.Location, r.TotalMarks, r.IsCancelled, r.HasResults);
    }
}