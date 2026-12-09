using Microsoft.EntityFrameworkCore;
using TuitionCoaching.Application.Common;
using TuitionCoaching.Domain.Entities;
using TuitionCoaching.Domain.Enums;
using Microsoft.Extensions.Logging;

namespace TuitionCoaching.Infrastructure.Engagement;

// Writes holidays and cancelled classes into the day trackers of tuition students.
// It is safe to repeat: a day that is already recorded is never touched, and a plan lock
// (the same one the tracker uses) stops it from racing with the teacher.
public partial class SchedulerService
{
    private const int MaxPlansPerHoliday = 5000;

    private async Task<int> ApplyHolidaysAsync(CancellationToken ct)
    {
        var today = BdTime.Today;

        var holidays = await _db.ClassHolidays.IgnoreQueryFilters().AsNoTracking()
            .Where(h => h.AppliedAt == null && h.Date <= today)
            .OrderBy(h => h.Date)
            .Select(h => new { h.Id, h.OrganizationId, h.BatchId, h.Date, h.Kind, h.Reason })
            .Take(50)
            .ToListAsync(ct);

        var written = 0;

        foreach (var h in holidays)
        {
            var plans = _db.StudentPlans.IgnoreQueryFilters().AsNoTracking()
                .Where(p => p.OrganizationId == h.OrganizationId && p.IsActive
                            && p.Enrollment.IsActive && p.Enrollment.Student.IsActive);

            if (h.BatchId is { } batchId) plans = plans.Where(p => p.Enrollment.BatchId == batchId);

            var planIds = await plans.Select(p => p.Id).Take(MaxPlansPerHoliday).ToListAsync(ct);

            foreach (var planId in planIds)
            {
                try
                {
                    if (await ApplyToPlanAsync(planId, h.OrganizationId, h.Date, h.Kind, h.Reason, ct)) written++;
                }
                catch (DbUpdateException ex)
                {
                    _logger.LogWarning(ex, "Could not write holiday {HolidayId} into plan {PlanId}", h.Id, planId);
                }
                finally
                {
                    _db.ChangeTracker.Clear();
                }
            }

            // A huge list may not have been finished: leave it for the next minute
            if (planIds.Count < MaxPlansPerHoliday)
            {
                await _db.ClassHolidays.IgnoreQueryFilters()
                    .Where(x => x.Id == h.Id)
                    .ExecuteUpdateAsync(s => s.SetProperty(x => x.AppliedAt, (DateTime?)DateTime.UtcNow), ct);
            }
        }

        return written;
    }

    private async Task<bool> ApplyToPlanAsync(
        Guid planId, Guid orgId, DateOnly date, HolidayKind kind, string? reason, CancellationToken ct)
    {
        await using var tx = await _db.Database.BeginTransactionAsync(ct);
        await LockAsync(planId, ct);

        var active = await _db.StudentPlans.IgnoreQueryFilters().AsNoTracking()
            .AnyAsync(p => p.Id == planId && p.IsActive, ct);

        if (!active) return false;

        // Only the running cycle is changed. A finished (and billed) cycle is history.
        var cycle = await _db.TuitionCycles.IgnoreQueryFilters().AsNoTracking()
            .Where(c => c.PlanId == planId && c.Status == CycleStatus.Active)
            .OrderByDescending(c => c.Number)
            .Select(c => new { c.Id, c.StartDate, c.EndDate })
            .FirstOrDefaultAsync(ct);

        if (cycle is null || date < cycle.StartDate || (cycle.EndDate is { } end && date > end)) return false;

        // The teacher already recorded something on that date
        if (await _db.CycleDays.IgnoreQueryFilters().AnyAsync(d => d.PlanId == planId && d.Date == date, ct))
            return false;

        var note = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
        if (note is { Length: > 300 }) note = note[..300];

        _db.CycleDays.Add(new CycleDay
        {
            OrganizationId = orgId,
            CycleId = cycle.Id,
            PlanId = planId,
            Date = date,
            // A holiday is not a missed class. A cancelled class is a TeacherOff day that can get a makeup.
            Kind = kind == HolidayKind.Holiday ? DayKind.Holiday : DayKind.TeacherOff,
            IsCounted = false,
            Note = note
        });

        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return true;
    }
}