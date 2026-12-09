using System.Text;
using Microsoft.EntityFrameworkCore;
using TuitionCoaching.Application.Common;
using TuitionCoaching.Application.Common.Interfaces;
using TuitionCoaching.Application.Operations;
using TuitionCoaching.Domain.Entities;
using TuitionCoaching.Domain.Enums;
using TuitionCoaching.Infrastructure.Engagement;
using TuitionCoaching.Infrastructure.Persistence;

namespace TuitionCoaching.Infrastructure.Services;

public class HolidayService : IHolidayService
{
    private const int MaxStudents = 5000;
    private const int MaxListed = 300;

    private readonly AppDbContext _db;
    private readonly ICurrentUserService _currentUser;
    private readonly InboxWriter _inbox;

    public HolidayService(AppDbContext db, ICurrentUserService currentUser, InboxWriter inbox)
    {
        _db = db;
        _currentUser = currentUser;
        _inbox = inbox;
    }

    private bool IsTeacher => _currentUser.Role == nameof(UserRole.Teacher);

    // Tenant filter is automatic. A teacher reaches only their own batches.
    private IQueryable<Batch> ScopedBatches()
    {
        var q = _db.Batches.Where(b => b.IsActive);

        if (IsTeacher)
        {
            if (_currentUser.UserId is not { } uid) return q.Where(_ => false);
            q = q.Where(b => b.TeacherId == uid);
        }

        return q;
    }

    // =====================================================================
    // Create
    // =====================================================================

    public async Task<Result<HolidayDto>> CreateAsync(CreateHolidayRequest request, CancellationToken ct)
    {
        if (_currentUser.OrganizationId is not { } orgId || _currentUser.UserId is not { } userId)
            return Failures.Forbidden<HolidayDto>();

        var today = BdTime.Today;
        if (request.Date < today.AddDays(-30) || request.Date > today.AddDays(365))
            return Failures.Validation<HolidayDto>("The date must be within the last 30 days and the next year.");

        Guid? batchId = null;
        string? batchName = null;

        if (request.Kind == HolidayKind.Holiday)
        {
            if (IsTeacher)
                return Failures.Forbidden<HolidayDto>("Only the owner can declare a holiday for the whole institution.");
        }
        else
        {
            var batch = await ScopedBatches().AsNoTracking()
                .Where(b => b.Id == request.BatchId)
                .Select(b => new { b.Id, b.Name })
                .FirstOrDefaultAsync(ct);

            if (batch is null) return Failures.NotFound<HolidayDto>("Batch");

            batchId = batch.Id;
            batchName = batch.Name;
        }

        // A date can be closed only once. A batch cannot be cancelled on a holiday.
        var clash = await _db.ClassHolidays.AnyAsync(
            h => h.Date == request.Date && (h.BatchId == null || h.BatchId == batchId), ct);

        if (clash)
            return Failures.Conflict<HolidayDto>("This date is already a holiday or already cancelled.");

        var reason = string.IsNullOrWhiteSpace(request.Reason) ? null : request.Reason.Trim();

        var holiday = new ClassHoliday
        {
            OrganizationId = orgId,
            BatchId = batchId,
            Date = request.Date,
            Kind = request.Kind,
            Reason = reason,
            CreatedBy = userId
        };

        _db.ClassHolidays.Add(holiday);

        if (request.Notify) await QueueMessagesAsync(holiday, batchName, orgId, ct);

        try
        {
            // The holiday and every message are saved together or not at all
            await _db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            return Failures.Conflict<HolidayDto>("This date was closed by another request. Please reload.");
        }

        return Result<HolidayDto>.Success(ToDto(holiday, batchName));
    }

    private async Task QueueMessagesAsync(ClassHoliday holiday, string? batchName, Guid orgId, CancellationToken ct)
    {
        var enrollments = _db.Enrollments.AsNoTracking()
            .Where(e => e.IsActive && e.Student.IsActive && e.Batch.IsActive);

        if (holiday.BatchId is { } b) enrollments = enrollments.Where(e => e.BatchId == b);

        var students = await enrollments
            .Select(e => new { e.StudentId, e.Student.GuardianEmail, e.Student.UserId })
            .Distinct()
            .Take(MaxStudents)
            .ToListAsync(ct);

        if (students.Count == 0) return;

        var ids = students.Select(s => s.StudentId).ToList();

        var family = await _db.StudentGuardians.AsNoTracking()
            .Where(g => ids.Contains(g.StudentId))
            .Select(g => g.GuardianUserId)
            .ToListAsync(ct);

        family.AddRange(students.Where(s => s.UserId != null).Select(s => s.UserId!.Value));

        var institution = await _db.Organizations.AsNoTracking()
            .Where(o => o.Id == orgId)
            .Select(o => o.Name)
            .FirstOrDefaultAsync(ct) ?? string.Empty;

        var day = $"{EngagementTemplates.DayName(holiday.Date.DayOfWeek)}, {holiday.Date:dd-MM-yyyy}";
        var reasonText = holiday.Reason is null ? string.Empty : $" কারণ: {holiday.Reason}।";

        string title;
        string body;

        if (holiday.Kind == HolidayKind.Holiday)
        {
            title = $"ছুটি: {day}";
            body = $"{institution}: {day} ছুটি, ক্লাস হবে না।{reasonText}";
        }
        else
        {
            title = $"ক্লাস বাতিল: {batchName}";
            body = $"{batchName}: {day} তারিখের ক্লাস বাতিল।{reasonText}";
        }

        await _inbox.AddAsync(
            family, InboxType.ClassNotice, title, body, $"hol:{holiday.Id:N}", orgId, null, holiday.BatchId, ct);

        // One email per address, even when two students share it
        var targets = students
            .Where(s => !string.IsNullOrWhiteSpace(s.GuardianEmail))
            .GroupBy(s => s.GuardianEmail!.Trim().ToLowerInvariant())
            .Select(g => new EmailTarget(g.Key, $"hol:{holiday.Id:N}:{g.First().StudentId:N}", g.First().StudentId, null))
            .ToList();

        var mail = new StringBuilder()
            .AppendLine("প্রিয় অভিভাবক,")
            .AppendLine()
            .AppendLine(body)
            .AppendLine()
            .AppendLine("ধন্যবাদ।")
            .AppendLine(institution)
            .ToString();

        await _inbox.AddEmailsAsync(
            targets, NotificationType.ClassNotice, $"{title} - {institution}", mail, orgId, false, ct);
    }

    // =====================================================================
    // List and delete
    // =====================================================================

    public async Task<Result<IReadOnlyList<HolidayDto>>> ListAsync(HolidayListQuery query, CancellationToken ct)
    {
        var from = query.From ?? BdTime.Today;
        var to = query.To ?? from.AddDays(90);

        if (to < from) return Failures.Validation<IReadOnlyList<HolidayDto>>("The start date must be before the end date.");
        if (to.DayNumber - from.DayNumber > 400)
            return Failures.Validation<IReadOnlyList<HolidayDto>>("The range can be at most 400 days.");

        var q = _db.ClassHolidays.AsNoTracking().Where(h => h.Date >= from && h.Date <= to);

        if (query.BatchId is { } batchId) q = q.Where(h => h.BatchId == null || h.BatchId == batchId);

        // A teacher sees institution holidays and the cancellations of their own batches
        if (IsTeacher)
        {
            if (_currentUser.UserId is not { } uid) return Failures.Forbidden<IReadOnlyList<HolidayDto>>();
            q = q.Where(h => h.BatchId == null || _db.Batches.Any(b => b.Id == h.BatchId && b.TeacherId == uid));
        }

        var rows = await q.OrderBy(h => h.Date).ThenBy(h => h.Id).Take(MaxListed).ToListAsync(ct);

        var ids = rows.Where(h => h.BatchId != null).Select(h => h.BatchId!.Value).Distinct().ToList();
        var names = ids.Count == 0
            ? new Dictionary<Guid, string>()
            : await _db.Batches.AsNoTracking().Where(b => ids.Contains(b.Id)).ToDictionaryAsync(b => b.Id, b => b.Name, ct);

        IReadOnlyList<HolidayDto> items = rows
            .Select(h => ToDto(h, h.BatchId is { } b ? names.GetValueOrDefault(b) : null))
            .ToList();

        return Result<IReadOnlyList<HolidayDto>>.Success(items);
    }

    public async Task<Result<bool>> DeleteAsync(Guid id, CancellationToken ct)
    {
        var holiday = await _db.ClassHolidays.FirstOrDefaultAsync(h => h.Id == id, ct);
        if (holiday is null) return Failures.NotFound<bool>("Holiday");

        if (IsTeacher)
        {
            // A teacher can remove only the cancellation of their own batch
            var own = holiday.BatchId is { } b && await ScopedBatches().AnyAsync(x => x.Id == b, ct);
            if (!own) return Failures.NotFound<bool>("Holiday");
        }

        if (holiday.AppliedAt is not null)
            return Failures.Conflict<bool>(
                "This date was already applied to the day trackers. Remove those day entries by hand.");

        _db.ClassHolidays.Remove(holiday);
        await _db.SaveChangesAsync(ct);

        return Result<bool>.Success(true);
    }

    private static HolidayDto ToDto(ClassHoliday h, string? batchName)
        => new(h.Id, h.Date, h.Kind, h.BatchId, batchName, h.Reason, h.AppliedAt != null, h.CreatedAt);
}