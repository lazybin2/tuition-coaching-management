using Microsoft.EntityFrameworkCore;
using TuitionCoaching.Application.Exams;
using TuitionCoaching.Domain.Entities;
using TuitionCoaching.Domain.Enums;
using TuitionCoaching.Infrastructure.Persistence;

namespace TuitionCoaching.Infrastructure.Engagement;

public enum ExamNoticeKind
{
    Scheduled = 1,
    Updated = 2,
    Cancelled = 3,
    DayBefore = 4,
    HourBefore = 5
}

// Adds the messages of one exam event. It never saves: the caller saves, so the exam change and
// its messages are stored together in one transaction.
// It works without a logged-in user (the reminder job), so every query bypasses the tenant filter
// ON PURPOSE. Callers have already checked access to the exam.
public class ExamNotifier
{
    private readonly AppDbContext _db;
    private readonly InboxWriter _inbox;

    public ExamNotifier(AppDbContext db, InboxWriter inbox)
    {
        _db = db;
        _inbox = inbox;
    }

    public async Task NotifyAsync(Guid examId, ExamNoticeKind kind, string? note, CancellationToken ct)
    {
        var exam = await _db.Exams.IgnoreQueryFilters().AsNoTracking()
            .Where(x => x.Id == examId)
            .Select(x => new
            {
                x.Id, x.OrganizationId, x.BatchId, BatchName = x.Batch.Name, TeacherId = x.Batch.TeacherId,
                x.Title, x.Subject, x.Date, x.StartTime, x.DurationMinutes, x.Syllabus, x.Location, x.ScheduleVersion
            })
            .FirstOrDefaultAsync(ct);

        if (exam is null) return;

        var institution = await _db.Organizations.AsNoTracking()
            .Where(o => o.Id == exam.OrganizationId)
            .Select(o => o.Name)
            .FirstOrDefaultAsync(ct) ?? string.Empty;

        var students = await _db.Enrollments.IgnoreQueryFilters().AsNoTracking()
            .Where(e => e.BatchId == exam.BatchId && e.IsActive && e.Student.IsActive)
            .Select(e => new { e.StudentId, e.Student.GuardianEmail, e.Student.UserId })
            .Take(500)
            .ToListAsync(ct);

        var studentIds = students.Select(s => s.StudentId).ToList();

        var family = await _db.StudentGuardians.IgnoreQueryFilters().AsNoTracking()
            .Where(g => studentIds.Contains(g.StudentId))
            .Select(g => g.GuardianUserId)
            .ToListAsync(ct);

        family.AddRange(students.Where(s => s.UserId != null).Select(s => s.UserId!.Value));

        var minutes = 0;
        if (exam.StartTime is { } start)
        {
            minutes = Math.Max(1, (int)Math.Ceiling((ExamTime.ToUtc(exam.Date, start) - DateTime.UtcNow).TotalMinutes));
        }

        var notice = new ExamNotice(
            institution, exam.BatchName, exam.Title, exam.Subject, exam.Date, exam.StartTime,
            exam.DurationMinutes, exam.Syllabus, exam.Location, note);

        var inboxType = kind switch
        {
            ExamNoticeKind.Cancelled => InboxType.ExamCancelled,
            ExamNoticeKind.DayBefore or ExamNoticeKind.HourBefore => InboxType.ExamReminder,
            _ => InboxType.ExamScheduled
        };

        var (title, body) = ExamTemplates.Inbox(kind, notice, minutes);
        var key = $"exam{(int)kind}:{exam.Id:N}:{exam.ScheduleVersion}";

        // Students and guardians (one message per person, even with several children in the batch)
        await _inbox.AddAsync(family, inboxType, title, body, key, exam.OrganizationId, null, exam.BatchId, ct);

        // The teacher (or the owners when the batch has no teacher) also gets the reminders
        if (kind is ExamNoticeKind.DayBefore or ExamNoticeKind.HourBefore)
        {
            var staff = new List<Guid>();

            if (exam.TeacherId is { } teacher) staff.Add(teacher);
            else
            {
                staff.AddRange(await _db.Memberships.AsNoTracking()
                    .Where(m => m.OrganizationId == exam.OrganizationId && m.IsActive && m.Role == UserRole.Owner)
                    .Select(m => m.UserId)
                    .ToListAsync(ct));
            }

            await _inbox.AddAsync(staff, inboxType, title, body, key + ":s", exam.OrganizationId, null, exam.BatchId, ct);
        }

        // Email to the guardians. No email one hour before, inbox and push are enough then.
        if (kind != ExamNoticeKind.HourBefore)
        {
            var (subject, mailBody) = ExamTemplates.Email(kind, notice, minutes);
            var mailType = kind == ExamNoticeKind.DayBefore ? NotificationType.ExamReminder : NotificationType.ExamScheduled;

            // One email per address, even when two students share it
            var recipients = students
                .Where(s => !string.IsNullOrWhiteSpace(s.GuardianEmail))
                .GroupBy(s => s.GuardianEmail!.Trim().ToLowerInvariant())
                .Select(g => g.First());

            foreach (var s in recipients)
            {
                await _inbox.QueueEmailAsync(
                    exam.OrganizationId, s.StudentId, mailType, s.GuardianEmail!.Trim(), subject, mailBody,
                    $"xm{(int)kind}:{exam.Id:N}:{exam.ScheduleVersion}:{s.StudentId:N}", ct);
            }
        }
    }
}