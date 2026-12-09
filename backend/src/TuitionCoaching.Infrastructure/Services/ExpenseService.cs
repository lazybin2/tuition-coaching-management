using Microsoft.EntityFrameworkCore;
using TuitionCoaching.Application.Coaching;
using TuitionCoaching.Application.Common;
using TuitionCoaching.Application.Common.Interfaces;
using TuitionCoaching.Domain.Entities;
using TuitionCoaching.Infrastructure.Persistence;

namespace TuitionCoaching.Infrastructure.Services;

public class ExpenseService : IExpenseService
{
    private readonly AppDbContext _db;
    private readonly ICurrentUserService _currentUser;

    public ExpenseService(AppDbContext db, ICurrentUserService currentUser)
    {
        _db = db;
        _currentUser = currentUser;
    }

    public async Task<Result<ExpenseList>> ListAsync(ExpenseListQuery query, CancellationToken ct)
    {
        var (page, pageSize) = QueryHelpers.NormalizePaging(query.Page, query.PageSize);

        // Tenant filter is automatic
        var q = _db.Expenses.AsNoTracking().AsQueryable();

        if (query.Month is { } m)
        {
            var month = new DateOnly(m.Year, m.Month, 1);
            var next = month.AddMonths(1);
            q = q.Where(e => e.Date >= month && e.Date < next);
        }

        if (query.Category is { } category) q = q.Where(e => e.Category == category);

        var total = await q.CountAsync(ct);
        var sum = await q.SumAsync(e => (decimal?)e.Amount, ct) ?? 0m;

        var items = await q
            .OrderByDescending(e => e.Date).ThenByDescending(e => e.CreatedAt).ThenBy(e => e.Id)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(e => new ExpenseDto(e.Id, e.Title, e.Category, e.Amount, e.Date, e.Note, e.CreatedAt))
            .ToListAsync(ct);

        return Result<ExpenseList>.Success(new ExpenseList(items, page, pageSize, total, sum));
    }

    public async Task<Result<ExpenseDto>> CreateAsync(ExpenseRequest request, CancellationToken ct)
    {
        var problem = CheckDate(request.Date);
        if (problem is not null) return Failures.Validation<ExpenseDto>(problem);

        var expense = new Expense { CreatedBy = _currentUser.UserId };
        Apply(expense, request);

        _db.Expenses.Add(expense);
        await _db.SaveChangesAsync(ct);

        return Result<ExpenseDto>.Success(ToDto(expense));
    }

    public async Task<Result<ExpenseDto>> UpdateAsync(Guid id, ExpenseRequest request, CancellationToken ct)
    {
        var problem = CheckDate(request.Date);
        if (problem is not null) return Failures.Validation<ExpenseDto>(problem);

        var expense = await _db.Expenses.FirstOrDefaultAsync(e => e.Id == id, ct);
        if (expense is null) return Failures.NotFound<ExpenseDto>("Expense");

        Apply(expense, request);
        await _db.SaveChangesAsync(ct);

        return Result<ExpenseDto>.Success(ToDto(expense));
    }

    // The audit log keeps the deleted values
    public async Task<Result<bool>> DeleteAsync(Guid id, CancellationToken ct)
    {
        var expense = await _db.Expenses.FirstOrDefaultAsync(e => e.Id == id, ct);
        if (expense is null) return Failures.NotFound<bool>("Expense");

        _db.Expenses.Remove(expense);
        await _db.SaveChangesAsync(ct);

        return Result<bool>.Success(true);
    }

    private static string? CheckDate(DateOnly date)
    {
        var today = BdTime.Today;
        return date > today || date < today.AddYears(-2)
            ? "The date must be within the last 2 years and not in the future."
            : null;
    }

    private static void Apply(Expense expense, ExpenseRequest request)
    {
        expense.Title = request.Title.Trim();
        expense.Category = request.Category;
        expense.Amount = request.Amount;
        expense.Date = request.Date;
        expense.Note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim();
    }

    private static ExpenseDto ToDto(Expense e)
        => new(e.Id, e.Title, e.Category, e.Amount, e.Date, e.Note, e.CreatedAt);
}