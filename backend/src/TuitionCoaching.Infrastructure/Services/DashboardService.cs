using Microsoft.EntityFrameworkCore;
using TuitionCoaching.Application.Common;
using TuitionCoaching.Application.Dashboard;
using TuitionCoaching.Infrastructure.Persistence;

namespace TuitionCoaching.Infrastructure.Services;

public class DashboardService : IDashboardService
{
    private const int TopDueCount = 10;
    private const int LongDueScanLimit = 5000;

    private readonly AppDbContext _db;

    public DashboardService(AppDbContext db) => _db = db;

    public async Task<Result<DashboardDto>> GetAsync(DateOnly? monthInput, CancellationToken ct)
    {
        var today = BdTime.Today;
        var currentMonth = new DateOnly(today.Year, today.Month, 1);
        var month = monthInput is { } m ? new DateOnly(m.Year, m.Month, 1) : currentMonth;

        if (month > currentMonth || month < currentMonth.AddMonths(-24))
            return Failures.Validation<DashboardDto>("Month must be within the last 24 months.");

        var next = month.AddMonths(1);

        // The tenant filter is automatic, so every query below sees only this institution.
        // Queries run one after another because a DbContext is not thread-safe.

        // Income = money actually received in this month
        var income = await _db.Payments
            .Where(p => p.PaidOn >= month && p.PaidOn < next)
            .SumAsync(p => (decimal?)p.Amount, ct) ?? 0m;

        // Collection rate = collected money for THIS month's fees / billed amount of this month
        var billed = await _db.Fees
            .Where(f => f.Month == month)
            .SumAsync(f => (decimal?)(f.Amount - f.Discount), ct) ?? 0m;

        var collected = await _db.Payments
            .Where(p => p.Fee.Month == month)
            .SumAsync(p => (decimal?)p.Amount, ct) ?? 0m;

        var rate = billed > 0 ? Math.Min(100m, Math.Round(collected / billed * 100m, 1)) : 0m;

        // Total outstanding balance (calculated, never stored)
        var totalDue = await _db.Fees
            .Select(f => f.Amount - f.Discount - f.Payments.Sum(p => p.Amount))
            .Where(b => b > 0)
            .SumAsync(b => (decimal?)b, ct) ?? 0m;

        var activeStudents = await _db.Students.CountAsync(s => s.IsActive, ct);
        var activeBatches = await _db.Batches.CountAsync(b => b.IsActive, ct);

        var chart = await BuildChartAsync(month, next, ct);
        var topDues = await GetTopDuesAsync(today, ct);
        var todayClasses = await GetTodayClassesAsync(today, ct);
        var longDues = await GetLongDuesAsync(today, ct);

        return Result<DashboardDto>.Success(new DashboardDto(
            today, month, income, billed, collected, rate, totalDue,
            activeStudents, activeBatches, chart, topDues, todayClasses, longDues));
    }

    // Income of the last 6 months in ONE grouped query
    private async Task<IReadOnlyList<MonthlyIncome>> BuildChartAsync(DateOnly month, DateOnly next, CancellationToken ct)
    {
        var start = month.AddMonths(-5);

        var grouped = await _db.Payments
            .Where(p => p.PaidOn >= start && p.PaidOn < next)
            .GroupBy(p => new { p.PaidOn.Year, p.PaidOn.Month })
            .Select(g => new { g.Key.Year, g.Key.Month, Total = g.Sum(p => p.Amount) })
            .ToListAsync(ct);

        return Enumerable.Range(0, 6)
            .Select(i =>
            {
                var m = start.AddMonths(i);
                var hit = grouped.FirstOrDefault(x => x.Year == m.Year && x.Month == m.Month);
                return new MonthlyIncome(m, hit?.Total ?? 0m);
            })
            .ToList();
    }

    private async Task<IReadOnlyList<DueItem>> GetTopDuesAsync(DateOnly today, CancellationToken ct)
    {
        var rows = await _db.Fees
            .Where(f => f.DueDate < today)
            .Select(f => new
            {
                f.Id,
                StudentId = f.Enrollment.StudentId,
                StudentName = f.Enrollment.Student.Name,
                Phone = f.Enrollment.Student.GuardianPhone,
                BatchName = f.Enrollment.Batch.Name,
                f.Month,
                f.DueDate,
                Balance = f.Amount - f.Discount - f.Payments.Sum(p => p.Amount)
            })
            .Where(x => x.Balance > 0)
            .OrderByDescending(x => x.Balance)
            .ThenBy(x => x.DueDate)
            .Take(TopDueCount)
            .ToListAsync(ct);

        return rows
            .Select(r => new DueItem(
                r.Id, r.StudentId, r.StudentName, r.Phone, r.BatchName, r.Month, r.DueDate,
                r.Balance, today.DayNumber - r.DueDate.DayNumber))
            .ToList();
    }

    private async Task<IReadOnlyList<TodayClass>> GetTodayClassesAsync(DateOnly today, CancellationToken ct)
    {
        // Day abbreviations never overlap (Sat, Sun, Mon, Tue, Wed, Thu, Fri), so Contains is safe
        var dayKey = DayKey(today.DayOfWeek);

        var rows = await _db.Batches
            .Where(b => b.IsActive && b.Days.Contains(dayKey))
            .OrderBy(b => b.StartTime)
            .Take(50)
            .Select(b => new
            {
                b.Id,
                b.Name,
                b.TeacherId,
                b.StartTime,
                b.EndTime,
                Students = b.Enrollments.Count(e => e.IsActive),
                Logged = b.ClassSessions.Any(s => s.Date == today)
            })
            .ToListAsync(ct);

        // One query for all teacher names, not one per batch
        var teacherIds = rows.Where(r => r.TeacherId.HasValue).Select(r => r.TeacherId!.Value).Distinct().ToList();
        var names = teacherIds.Count == 0
            ? new Dictionary<Guid, string>()
            : await _db.Users.AsNoTracking()
                .Where(u => teacherIds.Contains(u.Id))
                .ToDictionaryAsync(u => u.Id, u => u.Name, ct);

        return rows
            .Select(r => new TodayClass(
                r.Id, r.Name,
                r.TeacherId is { } t && names.TryGetValue(t, out var n) ? n : null,
                r.StartTime, r.EndTime, r.Students, r.Logged))
            .ToList();
    }

    // Overdue unpaid fees are read with a minimal projection and grouped in memory.
    // The scan limit protects the server on very large data sets.
    private async Task<IReadOnlyList<LongDueAlert>> GetLongDuesAsync(DateOnly today, CancellationToken ct)
    {
        var rows = await _db.Fees
            .Where(f => f.DueDate < today)
            .Select(f => new
            {
                StudentId = f.Enrollment.StudentId,
                StudentName = f.Enrollment.Student.Name,
                Phone = f.Enrollment.Student.GuardianPhone,
                Balance = f.Amount - f.Discount - f.Payments.Sum(p => p.Amount)
            })
            .Where(x => x.Balance > 0)
            .Take(LongDueScanLimit)
            .ToListAsync(ct);

        return rows
            .GroupBy(r => new { r.StudentId, r.StudentName, r.Phone })
            .Select(g => new LongDueAlert(
                g.Key.StudentId, g.Key.StudentName, g.Key.Phone, g.Count(), g.Sum(x => x.Balance)))
            .Where(a => a.MonthsDue >= 2)
            .OrderByDescending(a => a.TotalDue)
            .Take(20)
            .ToList();
    }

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