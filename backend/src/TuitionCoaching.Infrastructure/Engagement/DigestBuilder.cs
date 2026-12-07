using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using TuitionCoaching.Application.Common;
using TuitionCoaching.Application.Engagement;
using TuitionCoaching.Domain.Enums;
using TuitionCoaching.Infrastructure.Payments;
using TuitionCoaching.Infrastructure.Persistence;

namespace TuitionCoaching.Infrastructure.Engagement;

public record DigestData(
    string Institution,
    string StudentName,
    string BatchName,
    DateOnly From,
    DateOnly To,
    int DaysRecorded,
    int HomeworkYes,
    int HomeworkNo,
    int StudyYes,
    int StudyNo,
    int Present,
    int Absent,
    int Late,
    int? CycleCounted,
    int? CycleTarget,
    IReadOnlyList<string> Remarks,
    decimal TotalDue)
{
    // A report with nothing in it is not worth sending
    public bool HasData => DaysRecorded > 0 || Present + Absent + Late > 0;
}

// Builds and sends progress reports. Works without a logged-in user (background job), so every
// query bypasses the tenant filter ON PURPOSE. Callers must already have checked access.
public class DigestBuilder
{
    private readonly AppDbContext _db;
    private readonly InboxWriter _inbox;
    private readonly PaymentSettings _app;

    public DigestBuilder(AppDbContext db, InboxWriter inbox, IOptions<PaymentSettings> app)
    {
        _db = db;
        _inbox = inbox;
        _app = app.Value;
    }

    public async Task<DigestData?> BuildAsync(
        Guid studentId, Guid batchId, DateOnly from, DateOnly to, Guid? cycleId, CancellationToken ct)
    {
        var batch = await _db.Batches.IgnoreQueryFilters().AsNoTracking()
            .Where(b => b.Id == batchId)
            .Select(b => new { b.Name, b.OrganizationId })
            .FirstOrDefaultAsync(ct);

        var student = await _db.Students.IgnoreQueryFilters().AsNoTracking()
            .Where(s => s.Id == studentId)
            .Select(s => s.Name)
            .FirstOrDefaultAsync(ct);

        if (batch is null || student is null) return null;

        var institution = await _db.Organizations.AsNoTracking()
            .Where(o => o.Id == batch.OrganizationId)
            .Select(o => o.Name)
            .FirstOrDefaultAsync(ct) ?? string.Empty;

        // Only reports the teacher saved. A row made only by a guardian has no teacher fields.
        var reports = await _db.DailyReports.IgnoreQueryFilters().AsNoTracking()
            .Where(r => r.StudentId == studentId && r.BatchId == batchId
                        && r.Date >= from && r.Date <= to && r.TeacherFilledAt != null)
            .OrderBy(r => r.Date)
            .Select(r => new { r.HomeworkDone, r.StudyDone, r.Remark })
            .ToListAsync(ct);

        var attendance = await _db.Attendances.IgnoreQueryFilters().AsNoTracking()
            .Where(a => a.StudentId == studentId && a.ClassSession.BatchId == batchId
                        && a.ClassSession.Date >= from && a.ClassSession.Date <= to)
            .GroupBy(a => a.Status)
            .Select(g => new { Status = g.Key, Count = g.Count() })
            .ToListAsync(ct);

        var cycleQuery = _db.TuitionCycles.IgnoreQueryFilters().AsNoTracking()
            .Where(c => c.Plan.Enrollment.StudentId == studentId && c.Plan.Enrollment.BatchId == batchId);

        cycleQuery = cycleId is { } wanted
            ? cycleQuery.Where(c => c.Id == wanted)
            : cycleQuery.Where(c => c.Status == CycleStatus.Active && c.Plan.IsActive);

        var cycle = await cycleQuery
            .OrderByDescending(c => c.Number)
            .Select(c => new
            {
                c.TargetDays,
                Counted = _db.CycleDays.IgnoreQueryFilters().Count(d => d.CycleId == c.Id && d.IsCounted)
            })
            .FirstOrDefaultAsync(ct);

        var due = await _db.Fees.IgnoreQueryFilters().AsNoTracking()
            .Where(f => f.Enrollment.StudentId == studentId)
            .Select(f => f.Amount - f.Discount - f.Payments.Sum(p => p.Amount))
            .Where(b => b > 0)
            .SumAsync(b => (decimal?)b, ct) ?? 0m;

        int Count(AttendanceStatus s) => attendance.Where(a => a.Status == s).Sum(a => a.Count);

        var remarks = reports
            .Where(r => !string.IsNullOrWhiteSpace(r.Remark))
            .Select(r => r.Remark!)
            .TakeLast(3)
            .ToList();

        return new DigestData(
            institution, student, batch.Name, from, to, reports.Count,
            reports.Count(r => r.HomeworkDone == true), reports.Count(r => r.HomeworkDone == false),
            reports.Count(r => r.StudyDone == true), reports.Count(r => r.StudyDone == false),
            Count(AttendanceStatus.Present), Count(AttendanceStatus.Absent), Count(AttendanceStatus.Late),
            cycle?.Counted, cycle?.TargetDays, remarks, due);
    }

    // Sends the report of each student to the guardians and the student account, and by email.
    // One report per student per day: sending again the same day is skipped.
    public async Task<DigestResult> SendAsync(
        Guid batchId, IReadOnlyCollection<Guid> studentIds, DateOnly from, DateOnly to,
        bool email, bool inApp, CancellationToken ct)
    {
        var ids = studentIds.Distinct().ToList();
        if (ids.Count == 0) return new DigestResult(0, 0, 0, 0);

        var students = await _db.Students.IgnoreQueryFilters().AsNoTracking()
            .Where(s => ids.Contains(s.Id) && s.IsActive)
            .Select(s => new { s.Id, s.GuardianEmail, s.ParentToken, s.UserId, s.OrganizationId })
            .ToListAsync(ct);

        var links = await _db.StudentGuardians.IgnoreQueryFilters().AsNoTracking()
            .Where(g => ids.Contains(g.StudentId))
            .Select(g => new { g.StudentId, g.GuardianUserId })
            .ToListAsync(ct);

        var today = BdTime.Today;
        var sent = 0;
        var noData = 0;
        var already = 0;
        var noRecipient = 0;

        foreach (var s in students)
        {
            var userIds = links.Where(l => l.StudentId == s.Id).Select(l => l.GuardianUserId).ToList();
            if (s.UserId is { } studentUser) userIds.Add(studentUser);

            var hasEmail = email && !string.IsNullOrWhiteSpace(s.GuardianEmail);
            var hasInbox = inApp && userIds.Count > 0;

            if (!hasEmail && !hasInbox) { noRecipient++; continue; }

            var data = await BuildAsync(s.Id, batchId, from, to, null, ct);
            if (data is null || !data.HasData) { noData++; continue; }

            var key = $"digest:{batchId}:{s.Id}:{today:yyyyMMdd}";
            var link = $"{_app.FrontendBaseUrl.TrimEnd('/')}/parent/{s.ParentToken}";
            var added = 0;

            if (hasInbox)
            {
                added += await _inbox.AddAsync(
                    userIds, InboxType.ReportDigest, $"প্রতিবেদন: {data.StudentName}",
                    EngagementTemplates.DigestShort(data), key, s.OrganizationId, s.Id, batchId, ct);
            }

            if (hasEmail)
            {
                var (subject, body) = EngagementTemplates.Digest(data, link);
                if (await _inbox.QueueEmailAsync(
                        s.OrganizationId, s.Id, NotificationType.ProgressDigest, s.GuardianEmail!, subject, body, key, ct))
                    added++;
            }

            if (added > 0) sent++;
            else already++;
        }

        await _db.SaveChangesAsync(ct);
        return new DigestResult(sent, noData, already, noRecipient);
    }
}