using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TuitionCoaching.Application.Exams;
using TuitionCoaching.Application.Common;

namespace TuitionCoaching.Infrastructure.Engagement;

// Exam reminders: one day before and one hour before. Each reminder is claimed with an atomic
// update of the exam row, so several server copies never send it twice.
public partial class SchedulerService
{
    // The day reminder may be late by this many hours (a server that was down for a while)
    private const int DayReminderCatchUpHours = 4;

    private ExamNotifier ExamNotifier => new(_db, _inbox);

    private async Task<int> SendExamRemindersAsync(CancellationToken ct)
    {
        var today = BdTime.Today;
        var last = today.AddDays(1);

        var exams = await _db.Exams.IgnoreQueryFilters().AsNoTracking()
            .Where(e => !e.IsCancelled && e.StartTime != null && e.Date >= today && e.Date <= last
                        && e.Batch.IsActive
                        && (e.DayReminderSentAt == null || e.HourReminderSentAt == null))
            .Select(e => new { e.Id, e.Date, e.StartTime, e.ScheduleVersion, e.DayReminderSentAt, e.HourReminderSentAt })
            .Take(200)
            .ToListAsync(ct);

        var sent = 0;

        foreach (var exam in exams)
        {
            var start = ExamTime.ToUtc(exam.Date, exam.StartTime!.Value);
            var now = DateTime.UtcNow;

            var dayFrom = start.AddHours(-24);
            var dayTo = dayFrom.AddHours(DayReminderCatchUpHours);

            if (exam.DayReminderSentAt is null && now >= dayFrom && now < dayTo && now < start.AddHours(-1))
            {
                if (await SendOneExamReminderAsync(exam.Id, exam.ScheduleVersion, ExamNoticeKind.DayBefore, ct)) sent++;
            }

            if (exam.HourReminderSentAt is null && now >= start.AddHours(-1) && now < start)
            {
                if (await SendOneExamReminderAsync(exam.Id, exam.ScheduleVersion, ExamNoticeKind.HourBefore, ct)) sent++;
            }
        }

        return sent;
    }

    private async Task<bool> SendOneExamReminderAsync(Guid examId, int version, ExamNoticeKind kind, CancellationToken ct)
    {
        try
        {
            await using var tx = await _db.Database.BeginTransactionAsync(ct);
            var now = DateTime.UtcNow;

            // Atomic claim: only one caller wins, and only for the version it read.
            // A reschedule in between changes the version, so this reminder is dropped.
            var claimed = kind == ExamNoticeKind.DayBefore
                ? await _db.Exams.IgnoreQueryFilters()
                    .Where(e => e.Id == examId && e.ScheduleVersion == version && !e.IsCancelled
                                && e.DayReminderSentAt == null)
                    .ExecuteUpdateAsync(s => s.SetProperty(e => e.DayReminderSentAt, (DateTime?)now), ct)
                : await _db.Exams.IgnoreQueryFilters()
                    .Where(e => e.Id == examId && e.ScheduleVersion == version && !e.IsCancelled
                                && e.HourReminderSentAt == null)
                    .ExecuteUpdateAsync(s => s.SetProperty(e => e.HourReminderSentAt, (DateTime?)now), ct);

            if (claimed == 0)
            {
                await tx.RollbackAsync(ct);
                return false;
            }

            // The claim and the messages are saved together or not at all
            await ExamNotifier.NotifyAsync(examId, kind, null, ct);
            await _db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return true;
        }
        catch (Exception ex) when (ex is DbUpdateException or InvalidOperationException)
        {
            _logger.LogWarning(ex, "Could not send exam reminder {Kind} for exam {ExamId}", kind, examId);
            return false;
        }
        finally
        {
            _db.ChangeTracker.Clear();
        }
    }
}