using Microsoft.EntityFrameworkCore;
using TuitionCoaching.Application.Common;
using TuitionCoaching.Application.Common.Interfaces;
using TuitionCoaching.Application.Portal;
using TuitionCoaching.Domain.Enums;
using TuitionCoaching.Infrastructure.Persistence;

namespace TuitionCoaching.Infrastructure.Services;

public class PortalService : IPortalService
{
    private readonly AppDbContext _db;
    private readonly ICurrentUserService _currentUser;

    public PortalService(AppDbContext db, ICurrentUserService currentUser)
    {
        _db = db;
        _currentUser = currentUser;
    }

    // Students and guardians have no workspace in their token, so the tenant filter would hide
    // everything. Every method below therefore bypasses it ON PURPOSE, and limits the rows by
    // the person's own connection instead (Student.UserId or StudentGuardian).

    // ---------- Student ----------

    public async Task<Result<IReadOnlyList<ChildSummary>>> ListMyRecordsAsync(CancellationToken ct)
    {
        if (_currentUser.UserId is not { } userId) return Failures.Forbidden<IReadOnlyList<ChildSummary>>();

        IReadOnlyList<ChildSummary> items = await _db.Students.IgnoreQueryFilters().AsNoTracking()
            .Where(s => s.UserId == userId && s.IsActive)
            .OrderBy(s => s.Name)
            .Select(s => new ChildSummary(
                s.Id, s.Name, s.ClassName,
                _db.Organizations.Where(o => o.Id == s.OrganizationId).Select(o => o.Name).FirstOrDefault() ?? string.Empty,
                s.PhotoUrl))
            .ToListAsync(ct);

        return Result<IReadOnlyList<ChildSummary>>.Success(items);
    }

    public async Task<Result<StudentReport>> GetMyReportAsync(Guid studentId, CancellationToken ct)
    {
        if (_currentUser.UserId is not { } userId) return Failures.Forbidden<StudentReport>();

        // Not my record: answer "not found", never reveal that the student exists
        var owned = await _db.Students.IgnoreQueryFilters().AsNoTracking()
            .AnyAsync(s => s.Id == studentId && s.UserId == userId && s.IsActive, ct);

        return owned
            ? await BuildAsync(studentId, true, ct)
            : Failures.NotFound<StudentReport>("Student");
    }

    // ---------- Guardian ----------

    public async Task<Result<IReadOnlyList<ChildSummary>>> ListChildrenAsync(CancellationToken ct)
    {
        if (_currentUser.UserId is not { } userId) return Failures.Forbidden<IReadOnlyList<ChildSummary>>();

        IReadOnlyList<ChildSummary> items = await _db.StudentGuardians.IgnoreQueryFilters().AsNoTracking()
            .Where(g => g.GuardianUserId == userId && g.Student.IsActive)
            .OrderBy(g => g.Student.Name)
            .Select(g => new ChildSummary(
                g.StudentId, g.Student.Name, g.Student.ClassName,
                _db.Organizations.Where(o => o.Id == g.Student.OrganizationId).Select(o => o.Name).FirstOrDefault() ?? string.Empty,
                g.Student.PhotoUrl))
            .ToListAsync(ct);

        return Result<IReadOnlyList<ChildSummary>>.Success(items);
    }

    public async Task<Result<StudentReport>> GetChildReportAsync(Guid studentId, CancellationToken ct)
    {
        if (_currentUser.UserId is not { } userId) return Failures.Forbidden<StudentReport>();

        var linked = await _db.StudentGuardians.IgnoreQueryFilters().AsNoTracking()
            .AnyAsync(g => g.GuardianUserId == userId && g.StudentId == studentId && g.Student.IsActive, ct);

        return linked
            ? await BuildAsync(studentId, true, ct)
            : Failures.NotFound<StudentReport>("Student");
    }

    // ---------- Public private-link ----------

    public async Task<Result<StudentReport>> GetReportByTokenAsync(string token, CancellationToken ct)
    {
        var value = (token ?? string.Empty).Trim().ToLowerInvariant();
        if (value.Length is < 32 or > 100) return Failures.NotFound<StudentReport>("Report");

        var studentId = await _db.Students.IgnoreQueryFilters().AsNoTracking()
            .Where(s => s.ParentToken == value && s.IsActive)
            .Select(s => (Guid?)s.Id)
            .FirstOrDefaultAsync(ct);

        return studentId is null
            ? Failures.NotFound<StudentReport>("Report")
            : await BuildAsync(studentId.Value, true, ct);
    }

    // ---------- Owner / Staff ----------

    // Tenant filter stays ON: another institution's student is "not found"
    public Task<Result<StudentReport>> GetReportForStaffAsync(Guid studentId, CancellationToken ct)
        => BuildAsync(studentId, false, ct);

    // ---------- Report ----------

    private async Task<Result<StudentReport>> BuildAsync(Guid studentId, bool ignoreFilters, CancellationToken ct)
    {
        IQueryable<T> F<T>(IQueryable<T> q) where T : class => ignoreFilters ? q.IgnoreQueryFilters() : q;

        var today = BdTime.Today;

        var student = await F(_db.Students.AsNoTracking())
            .Where(s => s.Id == studentId)
            .Select(s => new { s.Name, s.ClassName, s.School, s.OrganizationId })
            .FirstOrDefaultAsync(ct);

        if (student is null) return Failures.NotFound<StudentReport>("Student");

        var institution = await _db.Organizations.AsNoTracking()
            .Where(o => o.Id == student.OrganizationId)
            .Select(o => o.Name)
            .FirstOrDefaultAsync(ct) ?? string.Empty;

        // Attendance per batch in ONE grouped query
        var grouped = await F(_db.Attendances.AsNoTracking())
            .Where(a => a.StudentId == studentId)
            .GroupBy(a => new
            {
                a.ClassSession.BatchId,
                BatchName = a.ClassSession.Batch.Name,
                a.ClassSession.Batch.Subject
            })
            .Select(g => new
            {
                g.Key.BatchId,
                g.Key.BatchName,
                g.Key.Subject,
                Present = g.Count(x => x.Status == AttendanceStatus.Present),
                Absent = g.Count(x => x.Status == AttendanceStatus.Absent),
                Late = g.Count(x => x.Status == AttendanceStatus.Late)
            })
            .ToListAsync(ct);

        var attendance = grouped
            .Select(g =>
            {
                var total = g.Present + g.Absent + g.Late;
                var percent = total == 0 ? 0m : Math.Round((g.Present + g.Late) * 100m / total, 1);
                return new BatchAttendance(g.BatchId, g.BatchName, g.Subject, g.Present, g.Absent, g.Late, total, percent);
            })
            .OrderBy(a => a.BatchName)
            .ToList();

        // Last 10 classes of the batches this student is enrolled in, with the student's own status
        var recent = await F(_db.ClassSessions.AsNoTracking())
            .Where(s => s.Batch.Enrollments.Any(e => e.StudentId == studentId && e.IsActive))
            .OrderByDescending(s => s.Date).ThenByDescending(s => s.CreatedAt)
            .Take(10)
            .Select(s => new RecentClass(
                s.Date, s.Batch.Name, s.Topic, s.Homework,
                s.Attendances
                    .Where(a => a.StudentId == studentId)
                    .Select(a => (AttendanceStatus?)a.Status)
                    .FirstOrDefault()))
            .ToListAsync(ct);

        // Fees of the last 6 months. Balance is always calculated, never stored.
        var since = new DateOnly(today.Year, today.Month, 1).AddMonths(-5);

        var feeRows = await F(_db.Fees.AsNoTracking())
            .Where(f => f.Enrollment.StudentId == studentId && f.Month >= since)
            .OrderByDescending(f => f.Month)
            .Take(24)
            .Select(f => new
            {
                f.Id,
                f.Month,
                BatchName = f.Enrollment.Batch.Name,
                Net = f.Amount - f.Discount,
                Paid = f.Payments.Sum(p => p.Amount),
                f.DueDate
            })
            .ToListAsync(ct);

        var fees = feeRows
            .Select(f =>
            {
                var balance = f.Net - f.Paid;
                return new ReportFee(f.Id, f.Month, f.BatchName, f.Net, f.Paid, balance, f.DueDate,
                    balance > 0 && f.DueDate < today);
            })
            .ToList();

        // Total due across ALL months, not only the last six
        var totalDue = await F(_db.Fees.AsNoTracking())
            .Where(f => f.Enrollment.StudentId == studentId)
            .Select(f => f.Amount - f.Discount - f.Payments.Sum(p => p.Amount))
            .Where(b => b > 0)
            .SumAsync(b => (decimal?)b, ct) ?? 0m;

        return Result<StudentReport>.Success(new StudentReport(
            studentId, student.Name, student.ClassName, student.School, institution,
            today, attendance, recent, fees, totalDue));
    }
}