using Microsoft.EntityFrameworkCore;
using TuitionCoaching.Application.Coaching;
using TuitionCoaching.Application.Common;
using TuitionCoaching.Application.Common.Interfaces;
using TuitionCoaching.Domain.Entities;
using TuitionCoaching.Domain.Enums;
using TuitionCoaching.Infrastructure.Persistence;

namespace TuitionCoaching.Infrastructure.Services;

public class PayrollService : IPayrollService
{
    private const int MaxRows = 500;

    private sealed record Row(
        Guid Id, Guid UserId, string Name, DateOnly Month, PayMode Mode, decimal Rate, decimal Percent,
        int Classes, decimal FeeBase, decimal Calculated, decimal Adjustment, string? AdjustmentNote,
        bool IsFinalized, decimal Paid);

    private readonly AppDbContext _db;
    private readonly ICurrentUserService _currentUser;

    public PayrollService(AppDbContext db, ICurrentUserService currentUser)
    {
        _db = db;
        _currentUser = currentUser;
    }

    // Tenant filter is automatic for TeacherPay, SalaryRecord and SalaryPayment.
    // Memberships are NOT covered by it, so they are filtered by organization here.
    private IQueryable<Membership> PaidMembers(Guid orgId)
        => _db.Memberships.AsNoTracking().Where(m =>
            m.OrganizationId == orgId && m.IsActive && (m.Role == UserRole.Teacher || m.Role == UserRole.Owner));

    // =====================================================================
    // Pay setup
    // =====================================================================

    public async Task<Result<IReadOnlyList<TeacherPayDto>>> ListTeachersAsync(CancellationToken ct)
    {
        if (_currentUser.OrganizationId is not { } orgId) return Failures.Forbidden<IReadOnlyList<TeacherPayDto>>();

        var members = await PaidMembers(orgId)
            .Join(_db.Users, m => m.UserId, u => u.Id, (m, u) => new { m.UserId, m.Role, u.Name, u.Email })
            .OrderBy(x => x.Name).ThenBy(x => x.UserId)
            .Take(MaxRows)
            .ToListAsync(ct);

        var pays = (await _db.TeacherPays.AsNoTracking().ToListAsync(ct)).ToDictionary(p => p.UserId);

        IReadOnlyList<TeacherPayDto> items = members
            .Select(m =>
            {
                pays.TryGetValue(m.UserId, out var pay);
                return new TeacherPayDto(
                    m.UserId, m.Name, m.Email ?? string.Empty, m.Role,
                    pay is not null, pay?.Mode, pay?.Amount ?? 0m, pay?.Percent ?? 0m, pay?.IsActive ?? false);
            })
            .ToList();

        return Result<IReadOnlyList<TeacherPayDto>>.Success(items);
    }

    public async Task<Result<TeacherPayDto>> SetPayAsync(Guid userId, TeacherPayRequest request, CancellationToken ct)
    {
        if (_currentUser.OrganizationId is not { } orgId) return Failures.Forbidden<TeacherPayDto>();

        var member = await PaidMembers(orgId)
            .Where(m => m.UserId == userId)
            .Join(_db.Users, m => m.UserId, u => u.Id, (m, u) => new { m.Role, u.Name, u.Email })
            .FirstOrDefaultAsync(ct);

        if (member is null) return Failures.NotFound<TeacherPayDto>("Teacher");

        var pay = await _db.TeacherPays.FirstOrDefaultAsync(p => p.UserId == userId, ct);

        if (pay is null)
        {
            pay = new TeacherPay { UserId = userId };
            _db.TeacherPays.Add(pay);
        }

        pay.Mode = request.Mode;
        pay.Amount = request.Mode == PayMode.FeePercent ? 0m : request.Amount;
        pay.Percent = request.Mode == PayMode.FeePercent ? request.Percent : 0m;
        pay.IsActive = request.IsActive;

        try
        {
            await _db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            return Failures.Conflict<TeacherPayDto>("The pay setup was changed by another request. Please try again.");
        }

        return Result<TeacherPayDto>.Success(new TeacherPayDto(
            userId, member.Name, member.Email ?? string.Empty, member.Role,
            true, pay.Mode, pay.Amount, pay.Percent, pay.IsActive));
    }

    // =====================================================================
    // Payroll
    // =====================================================================

    public async Task<Result<GeneratePayrollResult>> GenerateAsync(GeneratePayrollRequest request, CancellationToken ct)
    {
        if (_currentUser.OrganizationId is not { } orgId) return Failures.Forbidden<GeneratePayrollResult>();

        var (month, error) = NormalizeMonth(request.Month);
        if (error is not null) return Failures.Validation<GeneratePayrollResult>(error);

        var next = month.AddMonths(1);

        var people = (await PaidMembers(orgId).Select(m => m.UserId).ToListAsync(ct)).ToHashSet();

        var configs = (await _db.TeacherPays.AsNoTracking().Where(p => p.IsActive).ToListAsync(ct))
            .Where(c => people.Contains(c.UserId))
            .ToList();

        var withoutPay = people.Count(id => configs.All(c => c.UserId != id));

        // Classes logged by each person in the month (one grouped query)
        var classes = (await _db.ClassSessions.AsNoTracking()
                .Where(s => s.Date >= month && s.Date < next && s.TakenBy != null)
                .GroupBy(s => s.TakenBy)
                .Select(g => new { Teacher = g.Key, Count = g.Count() })
                .ToListAsync(ct))
            .Where(x => x.Teacher != null)
            .ToDictionary(x => x.Teacher!.Value, x => x.Count);

        // Fees collected in the month from each teacher's batches (one grouped query)
        var collected = (await _db.Payments.AsNoTracking()
                .Where(p => p.PaidOn >= month && p.PaidOn < next && p.Fee.Enrollment.Batch.TeacherId != null)
                .GroupBy(p => p.Fee.Enrollment.Batch.TeacherId)
                .Select(g => new { Teacher = g.Key, Total = g.Sum(p => p.Amount) })
                .ToListAsync(ct))
            .Where(x => x.Teacher != null)
            .ToDictionary(x => x.Teacher!.Value, x => x.Total);

        var existing = await _db.SalaryRecords.Where(r => r.Month == month).ToDictionaryAsync(r => r.UserId, ct);

        var created = 0;
        var updated = 0;
        var skipped = 0;

        foreach (var config in configs)
        {
            var count = classes.GetValueOrDefault(config.UserId);
            var fees = collected.GetValueOrDefault(config.UserId);
            var calculated = Calculate(config, count, fees);

            if (existing.TryGetValue(config.UserId, out var record))
            {
                // A finalized salary is never recalculated
                if (record.IsFinalized) { skipped++; continue; }

                Fill(record, config, count, fees, calculated);
                updated++;
            }
            else
            {
                record = new SalaryRecord { UserId = config.UserId, Month = month };
                Fill(record, config, count, fees, calculated);
                _db.SalaryRecords.Add(record);
                created++;
            }
        }

        try
        {
            await _db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            return Failures.Conflict<GeneratePayrollResult>("Payroll was generated by another request. Please try again.");
        }

        return Result<GeneratePayrollResult>.Success(
            new GeneratePayrollResult(month, created, updated, skipped, withoutPay));
    }

    public async Task<Result<SalaryMonth>> ListAsync(DateOnly? monthInput, CancellationToken ct)
    {
        var (month, error) = NormalizeMonth(monthInput ?? BdTime.Today);
        if (error is not null) return Failures.Validation<SalaryMonth>(error);

        var rows = await Project(_db.SalaryRecords.AsNoTracking().Where(r => r.Month == month))
            .OrderBy(r => r.Name)
            .Take(MaxRows)
            .ToListAsync(ct);

        var items = rows.Select(ToDto).ToList();

        return Result<SalaryMonth>.Success(new SalaryMonth(
            month, items,
            items.Sum(i => i.Net),
            items.Sum(i => i.Paid),
            items.Where(i => i.IsFinalized && i.Balance > 0).Sum(i => i.Balance)));
    }

    public async Task<Result<SalaryDetail>> GetAsync(Guid id, CancellationToken ct)
    {
        var detail = await DetailAsync(id, ct);
        return detail is null ? Failures.NotFound<SalaryDetail>("Salary") : Result<SalaryDetail>.Success(detail);
    }

    public async Task<Result<SalaryDetail>> AdjustAsync(Guid id, AdjustSalaryRequest request, CancellationToken ct)
    {
        var record = await _db.SalaryRecords.FirstOrDefaultAsync(r => r.Id == id, ct);
        if (record is null) return Failures.NotFound<SalaryDetail>("Salary");

        if (record.IsFinalized)
            return Failures.Validation<SalaryDetail>("A finalized salary cannot be changed.");

        if (record.Calculated + request.Adjustment < 0)
            return Failures.Validation<SalaryDetail>("The deduction is more than the salary.");

        record.Adjustment = request.Adjustment;
        record.AdjustmentNote = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim();

        await _db.SaveChangesAsync(ct);
        return Result<SalaryDetail>.Success((await DetailAsync(id, ct))!);
    }

    public async Task<Result<SalaryDetail>> FinalizeAsync(Guid id, CancellationToken ct)
    {
        var record = await _db.SalaryRecords.FirstOrDefaultAsync(r => r.Id == id, ct);
        if (record is null) return Failures.NotFound<SalaryDetail>("Salary");

        if (record.IsFinalized) return Failures.Conflict<SalaryDetail>("This salary is already finalized.");

        record.IsFinalized = true;
        record.FinalizedAt = DateTime.UtcNow;

        await _db.SaveChangesAsync(ct);
        return Result<SalaryDetail>.Success((await DetailAsync(id, ct))!);
    }

    public async Task<Result<SalaryDetail>> PayAsync(Guid id, PaySalaryRequest request, CancellationToken ct)
    {
        var today = BdTime.Today;
        var paidOn = request.PaidOn ?? today;

        if (paidOn > today) return Failures.Validation<SalaryDetail>("Payment date cannot be in the future.");

        await using var tx = await _db.Database.BeginTransactionAsync(ct);

        // Serializes payments of one salary, so two people cannot overpay it together
        await _db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT pg_advisory_xact_lock(hashtext({id.ToString()}))", ct);

        var record = await _db.SalaryRecords
            .Where(r => r.Id == id)
            .Select(r => new { r.Id, r.IsFinalized, Net = r.Calculated + r.Adjustment, Paid = r.Payments.Sum(p => p.Amount) })
            .FirstOrDefaultAsync(ct);

        if (record is null) return Failures.NotFound<SalaryDetail>("Salary");
        if (!record.IsFinalized) return Failures.Validation<SalaryDetail>("Finalize the salary before paying it.");

        var balance = record.Net - record.Paid;
        if (balance <= 0) return Failures.Validation<SalaryDetail>("This salary is already fully paid.");

        if (request.Amount > balance)
            return Failures.Validation<SalaryDetail>($"Amount is more than the remaining balance ({balance:0.##}).");

        _db.SalaryPayments.Add(new SalaryPayment
        {
            SalaryRecordId = id,
            Amount = request.Amount,
            Method = request.Method,
            Reference = string.IsNullOrWhiteSpace(request.Reference) ? null : request.Reference.Trim(),
            PaidOn = paidOn,
            Note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim(),
            PaidBy = _currentUser.UserId
        });

        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        _db.ChangeTracker.Clear();
        return Result<SalaryDetail>.Success((await DetailAsync(id, ct))!);
    }

    public async Task<Result<IReadOnlyList<SalaryDto>>> GetMineAsync(CancellationToken ct)
    {
        if (_currentUser.UserId is not { } userId) return Failures.Forbidden<IReadOnlyList<SalaryDto>>();

        var rows = await Project(_db.SalaryRecords.AsNoTracking().Where(r => r.UserId == userId && r.IsFinalized))
            .OrderByDescending(r => r.Month)
            .Take(24)
            .ToListAsync(ct);

        IReadOnlyList<SalaryDto> items = rows.Select(ToDto).ToList();
        return Result<IReadOnlyList<SalaryDto>>.Success(items);
    }

    // =====================================================================
    // Helpers
    // =====================================================================

    private static (DateOnly Month, string? Error) NormalizeMonth(DateOnly input)
    {
        var today = BdTime.Today;
        var current = new DateOnly(today.Year, today.Month, 1);
        var month = new DateOnly(input.Year, input.Month, 1);

        return month > current || month < current.AddMonths(-12)
            ? (month, "Month must be within the last 12 months, up to the current month.")
            : (month, null);
    }

    private static decimal Calculate(TeacherPay config, int classes, decimal fees) => config.Mode switch
    {
        PayMode.FixedMonthly => config.Amount,
        PayMode.PerClass => Math.Round(classes * config.Amount, 2),
        _ => Math.Round(fees * config.Percent / 100m, 2)
    };

    private static void Fill(SalaryRecord record, TeacherPay config, int classes, decimal fees, decimal calculated)
    {
        record.Mode = config.Mode;
        record.Rate = config.Amount;
        record.Percent = config.Percent;
        record.Classes = classes;
        record.FeeBase = fees;
        record.Calculated = calculated;
    }

    private IQueryable<Row> Project(IQueryable<SalaryRecord> query)
        => query.Select(r => new Row(
            r.Id, r.UserId,
            _db.Users.Where(u => u.Id == r.UserId).Select(u => u.Name).FirstOrDefault() ?? string.Empty,
            r.Month, r.Mode, r.Rate, r.Percent, r.Classes, r.FeeBase, r.Calculated, r.Adjustment,
            r.AdjustmentNote, r.IsFinalized, r.Payments.Sum(p => p.Amount)));

    private async Task<SalaryDetail?> DetailAsync(Guid id, CancellationToken ct)
    {
        var row = await Project(_db.SalaryRecords.AsNoTracking().Where(r => r.Id == id)).FirstOrDefaultAsync(ct);
        if (row is null) return null;

        var payments = await _db.SalaryPayments.AsNoTracking()
            .Where(p => p.SalaryRecordId == id)
            .OrderBy(p => p.PaidOn).ThenBy(p => p.CreatedAt)
            .Select(p => new SalaryPaymentDto(p.Id, p.Amount, p.Method, p.Reference, p.PaidOn, p.Note))
            .ToListAsync(ct);

        return new SalaryDetail(ToDto(row), payments);
    }

    private static SalaryDto ToDto(Row r)
    {
        var net = r.Calculated + r.Adjustment;
        var balance = net - r.Paid;

        var status = !r.IsFinalized ? SalaryStatus.Draft
            : net <= 0 || balance <= 0 ? SalaryStatus.Paid
            : r.Paid > 0 ? SalaryStatus.Partial
            : SalaryStatus.Unpaid;

        return new SalaryDto(
            r.Id, r.UserId, r.Name, r.Month, r.Mode, r.Rate, r.Percent, r.Classes, r.FeeBase,
            r.Calculated, r.Adjustment, r.AdjustmentNote, net, r.Paid, balance, r.IsFinalized, status);
    }
}