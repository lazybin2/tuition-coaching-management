using Microsoft.EntityFrameworkCore;
using TuitionCoaching.Application.Announcements;
using TuitionCoaching.Application.Common;
using TuitionCoaching.Application.Common.Interfaces;
using TuitionCoaching.Domain.Entities;
using TuitionCoaching.Domain.Enums;
using TuitionCoaching.Infrastructure.Engagement;
using TuitionCoaching.Infrastructure.Persistence;

namespace TuitionCoaching.Infrastructure.Services;

// Announcements of one workspace (Owner and Teacher)
public class AnnouncementService : IAnnouncementService
{
    private const int MaxStudents = 5000;
    private const int MaxPerHour = 10;

    private sealed record Target(Guid StudentId, string? GuardianEmail, Guid? UserId);
    private sealed record Resolved(List<Target> Students, string? BatchName, Guid? BatchId);

    private readonly AppDbContext _db;
    private readonly ICurrentUserService _currentUser;
    private readonly InboxWriter _inbox;

    public AnnouncementService(AppDbContext db, ICurrentUserService currentUser, InboxWriter inbox)
    {
        _db = db;
        _currentUser = currentUser;
        _inbox = inbox;
    }

    private bool IsTeacher => _currentUser.Role == nameof(UserRole.Teacher);

    // Tenant filter is automatic. A teacher reaches only students of their own batches.
    private IQueryable<Student> ScopedStudents()
    {
        var q = _db.Students.Where(s => s.IsActive);

        if (IsTeacher)
        {
            if (_currentUser.UserId is not { } uid) return q.Where(_ => false);
            q = q.Where(s => s.Enrollments.Any(e => e.IsActive && e.Batch.IsActive && e.Batch.TeacherId == uid));
        }

        return q;
    }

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
    // Preview and send
    // =====================================================================

    public async Task<Result<AnnouncementPreview>> PreviewAsync(SendAnnouncementRequest request, CancellationToken ct)
    {
        if (_currentUser.OrganizationId is null) return Failures.Forbidden<AnnouncementPreview>();

        var resolved = await ResolveAsync(request.Audience, request.BatchId, request.StudentIds, ct);
        if (!resolved.Succeeded)
            return Result<AnnouncementPreview>.Failure(resolved.ErrorCode!, resolved.ErrorMessage!);

        var r = resolved.Value!;
        var family = await FamilyAsync(r.Students, ct);

        var emails = r.Students
            .Where(s => !string.IsNullOrWhiteSpace(s.GuardianEmail))
            .Select(s => s.GuardianEmail!.Trim().ToLowerInvariant())
            .Distinct()
            .Count();

        return Result<AnnouncementPreview>.Success(new AnnouncementPreview(
            r.Students.Count,
            request.SendInApp ? family.Count : 0,
            request.SendEmail ? emails : 0,
            r.BatchName));
    }

    public async Task<Result<AnnouncementDto>> SendAsync(SendAnnouncementRequest request, CancellationToken ct)
    {
        if (_currentUser.OrganizationId is not { } orgId || _currentUser.UserId is not { } userId)
            return Failures.Forbidden<AnnouncementDto>();

        // Stops one person from flooding everybody
        var since = DateTime.UtcNow.AddHours(-1);
        var recent = await _db.Announcements.AsNoTracking()
            .CountAsync(a => a.OrganizationId == orgId && a.SenderId == userId && a.CreatedAt > since, ct);

        if (recent >= MaxPerHour)
            return Failures.Conflict<AnnouncementDto>($"You can send at most {MaxPerHour} announcements per hour.");

        var resolved = await ResolveAsync(request.Audience, request.BatchId, request.StudentIds, ct);
        if (!resolved.Succeeded)
            return Result<AnnouncementDto>.Failure(resolved.ErrorCode!, resolved.ErrorMessage!);

        var r = resolved.Value!;
        if (r.Students.Count == 0) return Failures.Validation<AnnouncementDto>("No student matches this audience.");

        var sender = await _db.Users.AsNoTracking()
            .Where(u => u.Id == userId)
            .Select(u => u.Name)
            .FirstOrDefaultAsync(ct) ?? string.Empty;

        var institution = await _db.Organizations.AsNoTracking()
            .Where(o => o.Id == orgId)
            .Select(o => o.Name)
            .FirstOrDefaultAsync(ct) ?? string.Empty;

        var title = request.Title.Trim();
        var body = request.Body.Trim();

        var announcement = new Announcement
        {
            OrganizationId = orgId,
            SenderId = userId,
            SenderName = sender,
            Title = title,
            Body = body,
            Audience = request.Audience,
            BatchId = r.BatchId,
            SendInApp = request.SendInApp,
            SendEmail = request.SendEmail,
            AudienceSize = r.Students.Count,
            FanOutStatus = FanOutStatus.Done
        };

        _db.Announcements.Add(announcement);

        if (request.SendInApp)
        {
            var family = await FamilyAsync(r.Students, ct);

            announcement.InAppCount = await _inbox.AddAsync(
                family, InboxType.Announcement, title, AnnouncementTemplates.InboxBody(sender, body),
                $"ann:{announcement.Id:N}", orgId, null, r.BatchId, ct);
        }

        if (request.SendEmail)
        {
            // One email per address, even when two students share it
            var targets = r.Students
                .Where(s => !string.IsNullOrWhiteSpace(s.GuardianEmail))
                .GroupBy(s => s.GuardianEmail!.Trim().ToLowerInvariant())
                .Select(g => new EmailTarget(g.Key, $"ann:{announcement.Id:N}:{g.First().StudentId:N}", g.First().StudentId, null))
                .ToList();

            var (subject, mailBody) = AnnouncementTemplates.Staff(institution, sender, title, body);

            announcement.EmailCount = await _inbox.AddEmailsAsync(
                targets, NotificationType.Announcement, subject, mailBody, orgId, false, ct);
        }

        // The announcement and every message are saved together or not at all
        await _db.SaveChangesAsync(ct);
        return Result<AnnouncementDto>.Success(ToDto(announcement, r.BatchName));
    }

    // =====================================================================
    // History
    // =====================================================================

    public async Task<Result<PagedResult<AnnouncementDto>>> ListAsync(AnnouncementListQuery query, CancellationToken ct)
    {
        if (_currentUser.OrganizationId is not { } orgId) return Failures.Forbidden<PagedResult<AnnouncementDto>>();

        var (page, pageSize) = QueryHelpers.NormalizePaging(query.Page, query.PageSize);

        // Announcements are NOT covered by the tenant filter, so the workspace is filtered here
        var q = _db.Announcements.AsNoTracking().Where(a => a.OrganizationId == orgId);
        if (IsTeacher && _currentUser.UserId is { } uid) q = q.Where(a => a.SenderId == uid);

        var total = await q.CountAsync(ct);

        var rows = await q
            .OrderByDescending(a => a.CreatedAt).ThenBy(a => a.Id)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .ToListAsync(ct);

        var names = await BatchNamesAsync(rows, ct);
        var items = rows.Select(a => ToDto(a, a.BatchId is { } b ? names.GetValueOrDefault(b) : null)).ToList();

        return Result<PagedResult<AnnouncementDto>>.Success(new PagedResult<AnnouncementDto>(items, page, pageSize, total));
    }

    public async Task<Result<AnnouncementDto>> GetAsync(Guid id, CancellationToken ct)
    {
        if (_currentUser.OrganizationId is not { } orgId) return Failures.Forbidden<AnnouncementDto>();

        var q = _db.Announcements.AsNoTracking().Where(a => a.Id == id && a.OrganizationId == orgId);
        if (IsTeacher && _currentUser.UserId is { } uid) q = q.Where(a => a.SenderId == uid);

        var row = await q.FirstOrDefaultAsync(ct);
        if (row is null) return Failures.NotFound<AnnouncementDto>("Announcement");

        var names = await BatchNamesAsync(new List<Announcement> { row }, ct);
        return Result<AnnouncementDto>.Success(ToDto(row, row.BatchId is { } b ? names.GetValueOrDefault(b) : null));
    }

    // =====================================================================
    // Helpers
    // =====================================================================

    private async Task<Result<Resolved>> ResolveAsync(
        AnnouncementAudience audience, Guid? batchId, List<Guid>? studentIds, CancellationToken ct)
    {
        var q = ScopedStudents();
        string? batchName = null;
        Guid? resolvedBatch = null;
        int? expected = null;

        switch (audience)
        {
            case AnnouncementAudience.Batch:
            {
                if (batchId is not { } b) return Failures.Validation<Resolved>("Choose a batch.");

                var batch = await ScopedBatches().AsNoTracking()
                    .Where(x => x.Id == b)
                    .Select(x => new { x.Id, x.Name })
                    .FirstOrDefaultAsync(ct);

                if (batch is null) return Failures.NotFound<Resolved>("Batch");

                batchName = batch.Name;
                resolvedBatch = b;
                q = q.Where(s => s.Enrollments.Any(e => e.IsActive && e.BatchId == b));
                break;
            }

            case AnnouncementAudience.Students:
            {
                var ids = (studentIds ?? new List<Guid>()).Distinct().ToList();
                if (ids.Count == 0) return Failures.Validation<Resolved>("Choose at least one student.");

                expected = ids.Count;
                q = q.Where(s => ids.Contains(s.Id));
                break;
            }

            case AnnouncementAudience.Workspace:
                break;

            default:
                return Failures.Validation<Resolved>("Audience must be Workspace, Batch or Students.");
        }

        var rows = await q
            .OrderBy(s => s.Name).ThenBy(s => s.Id)
            .Select(s => new Target(s.Id, s.GuardianEmail, s.UserId))
            .Take(MaxStudents + 1)
            .ToListAsync(ct);

        if (rows.Count > MaxStudents)
            return Failures.Validation<Resolved>($"An announcement can reach at most {MaxStudents} students.");

        // A student outside the sender's scope (or from another workspace) looks "not found"
        if (expected is { } n && rows.Count != n)
            return Failures.Validation<Resolved>("Some students were not found among your active students.");

        return Result<Resolved>.Success(new Resolved(rows, batchName, resolvedBatch));
    }

    // Guardian accounts of these students, plus the students' own accounts
    private async Task<List<Guid>> FamilyAsync(List<Target> students, CancellationToken ct)
    {
        var ids = students.Select(s => s.StudentId).ToList();

        var family = await _db.StudentGuardians.AsNoTracking()
            .Where(g => ids.Contains(g.StudentId))
            .Select(g => g.GuardianUserId)
            .Distinct()
            .ToListAsync(ct);

        family.AddRange(students.Where(s => s.UserId != null).Select(s => s.UserId!.Value));
        return family.Distinct().ToList();
    }

    private async Task<Dictionary<Guid, string>> BatchNamesAsync(List<Announcement> rows, CancellationToken ct)
    {
        var ids = rows.Where(a => a.BatchId != null).Select(a => a.BatchId!.Value).Distinct().ToList();

        return ids.Count == 0
            ? new Dictionary<Guid, string>()
            : await _db.Batches.AsNoTracking()
                .Where(b => ids.Contains(b.Id))
                .ToDictionaryAsync(b => b.Id, b => b.Name, ct);
    }

    private static AnnouncementDto ToDto(Announcement a, string? batchName)
        => new(a.Id, a.Title, a.Body, a.Audience, a.BatchId, batchName, a.TargetTypes, a.SenderName,
            a.SendInApp, a.SendEmail, a.IsImportant, a.AudienceSize, a.InAppCount, a.EmailCount,
            a.FanOutStatus, a.CreatedAt);
}