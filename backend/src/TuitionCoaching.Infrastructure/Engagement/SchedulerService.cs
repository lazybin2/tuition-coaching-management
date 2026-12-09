using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TuitionCoaching.Application.Common;
using TuitionCoaching.Application.Cycles;
using TuitionCoaching.Application.Engagement;
using TuitionCoaching.Domain.Entities;
using TuitionCoaching.Domain.Enums;
using TuitionCoaching.Infrastructure.Notifications;
using TuitionCoaching.Infrastructure.Payments;
using TuitionCoaching.Infrastructure.Persistence;
using TuitionCoaching.Infrastructure.Services;

namespace TuitionCoaching.Infrastructure.Engagement;

// Background tasks. There is NO logged-in user here, so every query bypasses the tenant filter
// ON PURPOSE and every row is stamped with its OrganizationId by hand.
// Several server copies may run together: every task claims its work with an atomic update,
// a per-plan lock, or a unique key, so nothing happens twice.
public partial class SchedulerService : ISchedulerService
{
    private readonly AppDbContext _db;
    private readonly DigestBuilder _digest;
    private readonly InboxWriter _inbox;
    private readonly SchedulerSettings _settings;
    private readonly PaymentSettings _app;
    private readonly ILogger<SchedulerService> _logger;

    public SchedulerService(
        AppDbContext db, DigestBuilder digest, InboxWriter inbox,
        IOptions<SchedulerSettings> settings, IOptions<PaymentSettings> app,
        ILogger<SchedulerService> logger)
    {
        _db = db;
        _digest = digest;
        _inbox = inbox;
        _settings = settings.Value;
        _app = app.Value;
        _logger = logger;
    }

    public async Task<SchedulerRunResult> RunAllAsync(CancellationToken ct)
    {
        // Fees first, then roll Monthly cycles forward, then reports, then reminders
        var settled = await Safe("settle cycles", () => SettleCyclesAsync(null, ct));
        var rolled = await Safe("roll monthly", () => RollMonthlyAsync(ct));
        var holidays = await Safe("apply holidays", () => ApplyHolidaysAsync(ct));
        var digests = await Safe("send reports", () => SendDueDigestsAsync(ct));
        var reminders = await Safe("reminders", () => SendRemindersAsync(ct));
        reminders += await Safe("exam reminders", () => SendExamRemindersAsync(ct));
        var announced = await Safe("announcements", () => FanOutAnnouncementsAsync(ct));

        return new SchedulerRunResult(rolled, settled, digests, reminders, announced, holidays);
    }

    // One failing task must never stop the others
    private async Task<int> Safe(string name, Func<Task<int>> work)
    {
        try
        {
            return await work();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "Scheduler task '{Task}' failed", name);
            _db.ChangeTracker.Clear();
            return 0;
        }
    }

    // =====================================================================
    // 1) Monthly cycles: close the ones whose end date has passed and open the next
    // =====================================================================

    private async Task<int> RollMonthlyAsync(CancellationToken ct)
    {
        var today = BdTime.Today;

        var planIds = await _db.TuitionCycles.IgnoreQueryFilters().AsNoTracking()
            .Where(c => c.Status == CycleStatus.Active && c.EndDate < today
                        && c.Plan.Type == CycleType.Monthly && c.Plan.IsActive)
            .Select(c => c.PlanId)
            .Distinct()
            .Take(200)
            .ToListAsync(ct);

        var rolled = 0;

        foreach (var planId in planIds)
        {
            await using var tx = await _db.Database.BeginTransactionAsync(ct);
            await LockAsync(planId, ct);

            var cycle = await _db.TuitionCycles.IgnoreQueryFilters()
                .Where(c => c.PlanId == planId && c.Status == CycleStatus.Active)
                .OrderByDescending(c => c.Number)
                .FirstOrDefaultAsync(ct);

            if (cycle is null)
            {
                await tx.RollbackAsync(ct);
                continue;
            }

            var changed = false;
            var guard = 0;

            while (cycle.EndDate is { } end && end < today && guard++ < 40)
            {
                var start = end.AddDays(1);

                var next = new TuitionCycle
                {
                    OrganizationId = cycle.OrganizationId,
                    PlanId = planId,
                    Number = cycle.Number + 1,
                    StartDate = start,
                    EndDate = CycleRules.MonthlyEnd(start),
                    Status = CycleStatus.Active
                };

                cycle.Status = CycleStatus.Completed;
                cycle.CompletedAt = DateTime.UtcNow;
                _db.TuitionCycles.Add(next);

                cycle = next;
                changed = true;
            }

            if (changed)
            {
                await _db.SaveChangesAsync(ct);
                rolled++;
            }

            await tx.CommitAsync(ct);
            _db.ChangeTracker.Clear();
        }

        return rolled;
    }

    // =====================================================================
    // 2) Finished cycles: create the fee and tell everyone
    // =====================================================================

    private async Task<int> SettleCyclesAsync(Guid? planId, CancellationToken ct)
    {
        var today = BdTime.Today;
        var grace = DateTime.UtcNow.AddMinutes(-_settings.UndoGraceMinutes);

        var query = _db.TuitionCycles.IgnoreQueryFilters().AsNoTracking()
            .Where(c => c.SettledAt == null && c.Plan.IsActive && c.Plan.Enrollment.IsActive
                        && ((c.Status == CycleStatus.Completed && c.CompletedAt <= grace)
                            || (c.Status == CycleStatus.Active && c.EndDate <= today)));

        if (planId is { } only) query = query.Where(c => c.PlanId == only);

        var ids = await query.OrderBy(c => c.CreatedAt).Select(c => c.Id).Take(50).ToListAsync(ct);
        var settled = 0;

        foreach (var id in ids)
        {
            try
            {
                if (await SettleOneAsync(id, ct)) settled++;
            }
            catch (DbUpdateException ex)
            {
                _logger.LogWarning(ex, "Could not settle cycle {CycleId}", id);
            }

            _db.ChangeTracker.Clear();
        }

        return settled;
    }

    private async Task<bool> SettleOneAsync(Guid id, CancellationToken ct)
    {
        var planId = await _db.TuitionCycles.IgnoreQueryFilters().AsNoTracking()
            .Where(c => c.Id == id)
            .Select(c => (Guid?)c.PlanId)
            .FirstOrDefaultAsync(ct);

        if (planId is null) return false;

        await using var tx = await _db.Database.BeginTransactionAsync(ct);

        // The same lock is taken when a day is recorded or removed, so an Undo cannot race with billing
        await LockAsync(planId.Value, ct);

        var today = BdTime.Today;
        var grace = DateTime.UtcNow.AddMinutes(-_settings.UndoGraceMinutes);

        var cycle = await _db.TuitionCycles.IgnoreQueryFilters().FirstOrDefaultAsync(c => c.Id == id, ct);

        var eligible = cycle is not null && cycle.SettledAt == null
            && ((cycle.Status == CycleStatus.Completed && cycle.CompletedAt <= grace)
                || (cycle.Status == CycleStatus.Active && cycle.EndDate <= today));

        if (!eligible || cycle is null)
        {
            await tx.RollbackAsync(ct);
            return false;
        }

        var plan = await _db.StudentPlans.IgnoreQueryFilters().AsNoTracking()
            .Where(p => p.Id == cycle.PlanId)
            .Select(p => new
            {
                p.IsActive,
                p.OrganizationId,
                p.EnrollmentId,
                p.CycleFee,
                Discount = p.Enrollment.Discount,
                StudentId = p.Enrollment.StudentId,
                StudentName = p.Enrollment.Student.Name,
                BatchId = p.Enrollment.BatchId,
                BatchName = p.Enrollment.Batch.Name,
                TeacherId = p.Enrollment.Batch.TeacherId,
                GuardianEmail = p.Enrollment.Student.GuardianEmail,
                ParentToken = p.Enrollment.Student.ParentToken,
                StudentUserId = p.Enrollment.Student.UserId
            })
            .FirstAsync(ct);

        if (!plan.IsActive)
        {
            await tx.RollbackAsync(ct);
            return false;
        }

        // From here the cycle counts as handled
        cycle.SettledAt = DateTime.UtcNow;

        // A free cycle has no fee and no message
        if (plan.CycleFee <= 0)
        {
            await _db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return true;
        }

        var endDate = cycle.EndDate ?? today;
               var siblings = await new SiblingDiscountCalculator(_db).PercentsAsync(
            plan.OrganizationId, new[] { plan.StudentId }, ct);

        var discount = Math.Min(
            plan.Discount + SiblingDiscountCalculator.Part(siblings, plan.StudentId, plan.CycleFee),
            plan.CycleFee);
        var net = plan.CycleFee - discount;

        _db.Fees.Add(new Fee
        {
            OrganizationId = plan.OrganizationId,
            EnrollmentId = plan.EnrollmentId,
            CycleId = cycle.Id,
            Month = new DateOnly(cycle.StartDate.Year, cycle.StartDate.Month, 1),
            Amount = plan.CycleFee,
            Discount = discount,
            DueDate = endDate.AddDays(_settings.CycleFeeDueDays)
        });

        var counted = await _db.CycleDays.IgnoreQueryFilters()
            .CountAsync(d => d.CycleId == cycle.Id && d.IsCounted, ct);

        var institution = await _db.Organizations.AsNoTracking()
            .Where(o => o.Id == plan.OrganizationId)
            .Select(o => o.Name)
            .FirstOrDefaultAsync(ct) ?? string.Empty;

        var notice = new CycleNotice(
            institution, plan.StudentName, plan.BatchName, cycle.Number, cycle.StartDate, endDate,
            counted, net, endDate.AddDays(_settings.CycleFeeDueDays),
            $"{_app.FrontendBaseUrl.TrimEnd('/')}/parent/{plan.ParentToken}");

        // "Report at cycle end": the report is attached to the message
        var mode = await _db.ReportSchedules.IgnoreQueryFilters().AsNoTracking()
            .Where(s => s.BatchId == plan.BatchId)
            .Select(s => (ReportScheduleMode?)s.Mode)
            .FirstOrDefaultAsync(ct);

        DigestData? digest = mode == ReportScheduleMode.CycleEnd
            ? await _digest.BuildAsync(plan.StudentId, plan.BatchId, cycle.StartDate, endDate, cycle.Id, ct)
            : null;

        var key = $"cycle:{cycle.Id}";

        // Guardians and the student account
        var familyIds = await _db.StudentGuardians.IgnoreQueryFilters().AsNoTracking()
            .Where(g => g.StudentId == plan.StudentId)
            .Select(g => g.GuardianUserId)
            .ToListAsync(ct);

        if (plan.StudentUserId is { } studentUser) familyIds.Add(studentUser);

        var (familyTitle, familyBody) = EngagementTemplates.CycleGuardian(notice);
        await _inbox.AddAsync(familyIds, InboxType.CycleCompleted, familyTitle, familyBody, key,
            plan.OrganizationId, plan.StudentId, plan.BatchId, ct);

        // The teacher (or the owners when the batch has no teacher)
        var staffIds = new List<Guid>();

        if (plan.TeacherId is { } teacher) staffIds.Add(teacher);
        else
        {
            staffIds.AddRange(await _db.Memberships.AsNoTracking()
                .Where(m => m.OrganizationId == plan.OrganizationId && m.IsActive && m.Role == UserRole.Owner)
                .Select(m => m.UserId)
                .ToListAsync(ct));
        }

        var (staffTitle, staffBody) = EngagementTemplates.CycleTeacher(notice);
        await _inbox.AddAsync(staffIds, InboxType.CycleCompleted, staffTitle, staffBody, key,
            plan.OrganizationId, plan.StudentId, plan.BatchId, ct);

        if (!string.IsNullOrWhiteSpace(plan.GuardianEmail))
        {
            var (subject, body) = EngagementTemplates.CycleEmail(notice, digest);
            await _inbox.QueueEmailAsync(plan.OrganizationId, plan.StudentId, NotificationType.CycleCompleted,
                plan.GuardianEmail!, subject, body, $"cyclefee:{cycle.Id}", ct);
        }

        // Cycle, fee and every message are saved together or not at all
        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return true;
    }

    // =====================================================================
    // 3) Reports every N days
    // =====================================================================

    private async Task<int> SendDueDigestsAsync(CancellationToken ct)
    {
        var today = BdTime.Today;

        var due = await _db.ReportSchedules.IgnoreQueryFilters().AsNoTracking()
            .Where(s => s.Mode == ReportScheduleMode.EveryNDays && s.EveryDays != null
                        && s.NextSendDate != null && s.NextSendDate <= today)
            .Select(s => new { s.Id, s.BatchId, s.EveryDays, s.SendEmail, s.SendInApp })
            .Take(50)
            .ToListAsync(ct);

        var sent = 0;

        foreach (var schedule in due)
        {
            var days = schedule.EveryDays!.Value;
            var next = today.AddDays(days);

            // Atomic claim: only one server copy sends this round
            var claimed = await _db.ReportSchedules.IgnoreQueryFilters()
                .Where(s => s.Id == schedule.Id && s.NextSendDate <= today)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.NextSendDate, (DateOnly?)next), ct);

            if (claimed == 0) continue;

            var active = await _db.Batches.IgnoreQueryFilters().AsNoTracking()
                .AnyAsync(b => b.Id == schedule.BatchId && b.IsActive, ct);

            if (!active) continue;

            var studentIds = await _db.Enrollments.IgnoreQueryFilters().AsNoTracking()
                .Where(e => e.BatchId == schedule.BatchId && e.IsActive && e.Student.IsActive)
                .Select(e => e.StudentId)
                .Take(500)
                .ToListAsync(ct);

            var result = await _digest.SendAsync(
                schedule.BatchId, studentIds, today.AddDays(-(days - 1)), today,
                schedule.SendEmail, schedule.SendInApp, ct);

            sent += result.Sent;
            _db.ChangeTracker.Clear();
        }

        return sent;
    }

    // 4) Reminders
    private async Task<int> SendRemindersAsync(CancellationToken ct)
    {
        var bdNow = DateTime.UtcNow.AddHours(6);
        var today = DateOnly.FromDateTime(bdNow);
        var nowTime = TimeOnly.FromDateTime(bdNow);

        // A reminder is sent in the 4 hours after its time. A server that was down for longer skips it.
        var earliest = nowTime.AddHours(-4);
        var key = DayKey(today.DayOfWeek);

        var sent = 0;
        sent += await DayTrackerRemindersAsync(today, nowTime, earliest, key, ct);
        sent += await ReportRemindersAsync(today, nowTime, earliest, key, ct);
        sent += await CustomRemindersAsync(today, nowTime, earliest, key, ct);
        return sent;
    }

    private async Task<int> DayTrackerRemindersAsync(
        DateOnly today, TimeOnly nowTime, TimeOnly earliest, string key, CancellationToken ct)
    {
        var rows = await _db.ReminderSettings.AsNoTracking()
            .Where(s => s.DayTrackerEnabled && (s.LastDayTrackerDate == null || s.LastDayTrackerDate < today)
                        && s.DayTrackerTime <= nowTime && s.DayTrackerTime >= earliest)
            .Join(
                _db.Memberships.Where(m => m.IsActive && (m.Role == UserRole.Owner || m.Role == UserRole.Teacher)),
                s => new { s.UserId, s.OrganizationId },
                m => new { m.UserId, m.OrganizationId },
                (s, m) => new { s.Id, s.UserId, s.OrganizationId, m.Role, s.OnlyScheduledDays, s.DayTrackerTime })
            .Take(200)
            .ToListAsync(ct);

        var sent = 0;

        foreach (var r in rows)
        {
            await using var tx = await _db.Database.BeginTransactionAsync(ct);

            var claimed = await _db.ReminderSettings
                .Where(s => s.Id == r.Id && (s.LastDayTrackerDate == null || s.LastDayTrackerDate < today))
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.LastDayTrackerDate, (DateOnly?)today), ct);

            if (claimed == 0)
            {
                await tx.RollbackAsync(ct);
                continue;
            }

            var groups = await PlansNeedingDay(r.OrganizationId, r.UserId, r.Role, r.OnlyScheduledDays, key, today)
                .GroupBy(p => new { p.Enrollment.BatchId, p.Enrollment.Batch.Name })
                .Select(g => new { g.Key.Name, Count = g.Count() })
                .ToListAsync(ct);

            if (groups.Count > 0)
            {
                var (title, body) = EngagementTemplates.DayTracker(
                    today, groups.Sum(g => g.Count), Summarize(groups.Select(g => (g.Name, g.Count))), r.OnlyScheduledDays);

                await _inbox.AddAsync(new[] { r.UserId }, InboxType.ClassDayReminder, title, body,
                    $"daytrk:{r.UserId}:{today:yyyyMMdd}:{r.DayTrackerTime:HHmm}",
                    r.OrganizationId, null, null, ct);

                await _db.SaveChangesAsync(ct);
                sent++;
            }

            await tx.CommitAsync(ct);
            _db.ChangeTracker.Clear();
        }

        return sent;
    }

    private async Task<int> ReportRemindersAsync(
        DateOnly today, TimeOnly nowTime, TimeOnly earliest, string key, CancellationToken ct)
    {
        var rows = await _db.ReminderSettings.AsNoTracking()
            .Where(s => s.ReportEnabled && (s.LastReportDate == null || s.LastReportDate < today)
                        && s.ReportTime <= nowTime && s.ReportTime >= earliest)
            .Join(
                _db.Memberships.Where(m => m.IsActive && (m.Role == UserRole.Owner || m.Role == UserRole.Teacher)),
                s => new { s.UserId, s.OrganizationId },
                m => new { m.UserId, m.OrganizationId },
                (s, m) => new { s.Id, s.UserId, s.OrganizationId, m.Role, s.OnlyScheduledDays, s.ReportTime })
            .Take(200)
            .ToListAsync(ct);

        var sent = 0;

        foreach (var r in rows)
        {
            await using var tx = await _db.Database.BeginTransactionAsync(ct);

            var claimed = await _db.ReminderSettings
                .Where(s => s.Id == r.Id && (s.LastReportDate == null || s.LastReportDate < today))
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.LastReportDate, (DateOnly?)today), ct);

            if (claimed == 0)
            {
                await tx.RollbackAsync(ct);
                continue;
            }

            var query = _db.Enrollments.IgnoreQueryFilters().AsNoTracking()
                .Where(e => e.OrganizationId == r.OrganizationId && e.IsActive
                            && e.Student.IsActive && e.Batch.IsActive
                            && !_db.DailyReports.IgnoreQueryFilters().Any(x =>
                                x.BatchId == e.BatchId && x.StudentId == e.StudentId
                                && x.Date == today && x.TeacherFilledAt != null));

            if (r.Role == UserRole.Teacher) query = query.Where(e => e.Batch.TeacherId == r.UserId);
            if (r.OnlyScheduledDays) query = query.Where(e => e.Batch.Days.Contains(key));

            var groups = await query
                .GroupBy(e => new { e.BatchId, e.Batch.Name })
                .Select(g => new { g.Key.Name, Count = g.Count() })
                .ToListAsync(ct);

            if (groups.Count > 0)
            {
                var (title, body) = EngagementTemplates.ReportReminder(
                    today, groups.Sum(g => g.Count), Summarize(groups.Select(g => (g.Name, g.Count))), r.OnlyScheduledDays);

                await _inbox.AddAsync(new[] { r.UserId }, InboxType.ReportReminder, title, body,
                    $"rptrem:{r.UserId}:{today:yyyyMMdd}:{r.ReportTime:HHmm}",
                    r.OrganizationId, null, null, ct);

                await _db.SaveChangesAsync(ct);
                sent++;
            }

            await tx.CommitAsync(ct);
            _db.ChangeTracker.Clear();
        }

        return sent;
    }

    private async Task<int> CustomRemindersAsync(
        DateOnly today, TimeOnly nowTime, TimeOnly earliest, string key, CancellationToken ct)
    {
        var rows = await _db.CustomReminders.AsNoTracking()
            .Where(r => r.IsActive && (r.LastFiredDate == null || r.LastFiredDate < today)
                        && r.TimeOfDay <= nowTime && r.TimeOfDay >= earliest)
            .Take(200)
            .ToListAsync(ct);

        var sent = 0;

        foreach (var r in rows)
        {
            // Not a day of this reminder: leave it, it may fire on another day
            if (r.WeekDays is not null && !r.WeekDays.Split(',').Contains(key)) continue;

            await using var tx = await _db.Database.BeginTransactionAsync(ct);

            var claimed = await _db.CustomReminders
                .Where(x => x.Id == r.Id && (x.LastFiredDate == null || x.LastFiredDate < today))
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.LastFiredDate, (DateOnly?)today), ct);

            if (claimed == 0)
            {
                await tx.RollbackAsync(ct);
                continue;
            }

            await _inbox.AddAsync(new[] { r.UserId }, InboxType.CustomReminder, r.Title,
                string.IsNullOrWhiteSpace(r.Message) ? r.Title : r.Message!,
                $"custom:{r.Id}:{today:yyyyMMdd}", r.OrganizationId, null, null, ct);

            await _db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            _db.ChangeTracker.Clear();
            sent++;
        }

        return sent;
    }

    // Active plans with no day recorded today, in the batches this person works with
    private IQueryable<StudentPlan> PlansNeedingDay(
        Guid orgId, Guid userId, UserRole role, bool onlyScheduled, string key, DateOnly today)
    {
        var query = _db.StudentPlans.IgnoreQueryFilters().AsNoTracking()
            .Where(p => p.OrganizationId == orgId && p.IsActive
                        && p.Enrollment.IsActive && p.Enrollment.Student.IsActive && p.Enrollment.Batch.IsActive
                        && !_db.CycleDays.IgnoreQueryFilters().Any(d => d.PlanId == p.Id && d.Date == today));
                // No reminder on a holiday or when the class is cancelled
        query = query.Where(p => !_db.ClassHolidays.IgnoreQueryFilters().Any(h =>
            h.OrganizationId == orgId && h.Date == today && (h.BatchId == null || h.BatchId == p.Enrollment.BatchId)));

        if (role == UserRole.Teacher) query = query.Where(p => p.Enrollment.Batch.TeacherId == userId);

        // A Monthly plan has its own week days. Everything else follows the batch schedule.
        if (onlyScheduled)
        {
            query = query.Where(p => p.Type == CycleType.Monthly && p.WeekDays != null
                ? p.WeekDays.Contains(key)
                : p.Enrollment.Batch.Days.Contains(key));
        }

        return query;
    }

    // Helpers
    private static string Summarize(IEnumerable<(string Name, int Count)> groups)
        => string.Join(", ", groups.Take(3).Select(g => $"{g.Name} ({g.Count} জন)"));

    // Same lock as CycleService, so a day being recorded and billing never run together
    private Task LockAsync(Guid planId, CancellationToken ct)
        => _db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT pg_advisory_xact_lock(hashtext({planId.ToString()}))", ct);

    private static string DayKey(DayOfWeek day) => day switch
    {
        DayOfWeek.Saturday => "Sat",
        DayOfWeek.Sunday => "Sun",
        DayOfWeek.Monday => "Mon",
        DayOfWeek.Tuesday => "Tue",
        DayOfWeek.Wednesday => "Wed",
        DayOfWeek.Thursday => "Thu",
        _ => "Fri"
    };
}