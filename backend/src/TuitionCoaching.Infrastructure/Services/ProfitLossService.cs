using Microsoft.EntityFrameworkCore;
using TuitionCoaching.Application.Coaching;
using TuitionCoaching.Application.Common;
using TuitionCoaching.Infrastructure.Persistence;

namespace TuitionCoaching.Infrastructure.Services;

public class ProfitLossService : IProfitLossService
{
    private readonly AppDbContext _db;

    public ProfitLossService(AppDbContext db) => _db = db;

    public async Task<Result<ProfitLossDto>> GetAsync(DateOnly? input, CancellationToken ct)
    {
        var today = BdTime.Today;
        var current = new DateOnly(today.Year, today.Month, 1);
        var month = input is { } m ? new DateOnly(m.Year, m.Month, 1) : current;

        if (month > current || month < current.AddMonths(-24))
            return Failures.Validation<ProfitLossDto>("Month must be within the last 24 months.");

        var next = month.AddMonths(1);

        // The tenant filter is automatic, so every query below sees only this workspace.
        // Queries run one after another because a DbContext is not thread-safe.

        var incomeRows = await _db.Payments.AsNoTracking()
            .Where(p => p.PaidOn >= month && p.PaidOn < next)
            .GroupBy(p => p.Method)
            .Select(g => new { Method = g.Key, Total = g.Sum(p => p.Amount) })
            .ToListAsync(ct);

        var expenseRows = await _db.Expenses.AsNoTracking()
            .Where(e => e.Date >= month && e.Date < next)
            .GroupBy(e => e.Category)
            .Select(g => new { Category = g.Key, Total = g.Sum(e => e.Amount) })
            .ToListAsync(ct);

        var salaries = await _db.SalaryPayments.AsNoTracking()
            .Where(s => s.PaidOn >= month && s.PaidOn < next)
            .SumAsync(s => (decimal?)s.Amount, ct) ?? 0m;

        // Finalized salaries of this month that are still not fully paid
        var stillDue = await _db.SalaryRecords.AsNoTracking()
            .Where(r => r.Month == month && r.IsFinalized)
            .Select(r => r.Calculated + r.Adjustment - r.Payments.Sum(p => p.Amount))
            .Where(b => b > 0)
            .SumAsync(b => (decimal?)b, ct) ?? 0m;

        var income = incomeRows.Sum(x => x.Total);
        var expenses = expenseRows.Sum(x => x.Total);
        var cost = expenses + salaries;

        var trend = await BuildTrendAsync(month, next, ct);

        return Result<ProfitLossDto>.Success(new ProfitLossDto(
            month,
            income,
            incomeRows.OrderBy(x => x.Method).Select(x => new MethodAmount(x.Method, x.Total)).ToList(),
            expenses,
            expenseRows.OrderBy(x => x.Category).Select(x => new CategoryAmount(x.Category, x.Total)).ToList(),
            salaries,
            cost,
            income - cost,
            stillDue,
            trend));
    }

    // The last 6 months in three grouped queries
    private async Task<IReadOnlyList<MonthProfit>> BuildTrendAsync(DateOnly month, DateOnly next, CancellationToken ct)
    {
        var start = month.AddMonths(-5);

        var income = await _db.Payments.AsNoTracking()
            .Where(p => p.PaidOn >= start && p.PaidOn < next)
            .GroupBy(p => new { p.PaidOn.Year, p.PaidOn.Month })
            .Select(g => new { g.Key.Year, g.Key.Month, Total = g.Sum(p => p.Amount) })
            .ToListAsync(ct);

        var expenses = await _db.Expenses.AsNoTracking()
            .Where(e => e.Date >= start && e.Date < next)
            .GroupBy(e => new { e.Date.Year, e.Date.Month })
            .Select(g => new { g.Key.Year, g.Key.Month, Total = g.Sum(e => e.Amount) })
            .ToListAsync(ct);

        var salaries = await _db.SalaryPayments.AsNoTracking()
            .Where(s => s.PaidOn >= start && s.PaidOn < next)
            .GroupBy(s => new { s.PaidOn.Year, s.PaidOn.Month })
            .Select(g => new { g.Key.Year, g.Key.Month, Total = g.Sum(s => s.Amount) })
            .ToListAsync(ct);

        return Enumerable.Range(0, 6)
            .Select(i =>
            {
                var m = start.AddMonths(i);
                var inc = income.Where(x => x.Year == m.Year && x.Month == m.Month).Sum(x => x.Total);
                var cost = expenses.Where(x => x.Year == m.Year && x.Month == m.Month).Sum(x => x.Total)
                           + salaries.Where(x => x.Year == m.Year && x.Month == m.Month).Sum(x => x.Total);

                return new MonthProfit(m, inc, cost, inc - cost);
            })
            .ToList();
    }
}