using Microsoft.EntityFrameworkCore;
using TuitionCoaching.Application.Announcements;
using TuitionCoaching.Application.Common;
using TuitionCoaching.Application.Common.Interfaces;
using TuitionCoaching.Domain.Entities;
using TuitionCoaching.Domain.Enums;
using TuitionCoaching.Infrastructure.Engagement;
using TuitionCoaching.Infrastructure.Persistence;

namespace TuitionCoaching.Infrastructure.Services;

// Platform announcements (Platform Admin only; the controller enforces the policy).
// Named users are reached at once. Everyone / by account type is delivered by the background job.
public class PlatformAnnouncementService : IPlatformAnnouncementService
{
    private const int MaxPerHour = 20;

    private readonly AppDbContext _db;
    private readonly ICurrentUserService _currentUser;
    private readonly AnnouncementDelivery _delivery;

    public PlatformAnnouncementService(AppDbContext db, ICurrentUserService currentUser, AnnouncementDelivery delivery)
    {
        _db = db;
        _currentUser = currentUser;
        _delivery = delivery;
    }

    public async Task<Result<PlatformSendResult>> SendAsync(PlatformAnnouncementRequest request, CancellationToken ct)
    {
        if (_currentUser.UserId is not { } userId) return Failures.Forbidden<PlatformSendResult>();

        var since = DateTime.UtcNow.AddHours(-1);
        var recent = await _db.Announcements.AsNoTracking()
            .CountAsync(a => a.OrganizationId == null && a.SenderId == userId && a.CreatedAt > since, ct);

        if (recent >= MaxPerHour)
            return Failures.Conflict<PlatformSendResult>($"You can send at most {MaxPerHour} platform announcements per hour.");

        var sender = await _db.Users.AsNoTracking()
            .Where(u => u.Id == userId)
            .Select(u => u.Name)
            .FirstOrDefaultAsync(ct) ?? string.Empty;

        var announcement = new Announcement
        {
            OrganizationId = null,
            SenderId = userId,
            SenderName = sender,
            Title = request.Title.Trim(),
            Body = request.Body.Trim(),
            Audience = request.Audience,
            TargetTypes = request.Audience == AnnouncementAudience.AccountTypes
                ? string.Join(",", request.AccountTypes!.Distinct())
                : null,
            SendInApp = request.SendInApp,
            SendEmail = request.SendEmail,
            IsImportant = request.IsImportant,
            FanOutStatus = FanOutStatus.Pending
        };

        var notFound = new List<string>();

        if (request.Audience == AnnouncementAudience.Users)
        {
            var wanted = request.Emails!
                .Select(EmailHelper.Normalize)
                .Where(e => e.Length > 0)
                .Distinct()
                .ToList();

            var normalized = wanted.Select(e => e.ToUpperInvariant()).ToList();

            var found = await _db.Users.AsNoTracking()
                .Where(u => u.IsActive && u.NormalizedEmail != null && normalized.Contains(u.NormalizedEmail))
                .Select(u => new UserRow(u.Id, u.Email, u.EmailConfirmed))
                .ToListAsync(ct);

            if (found.Count == 0) return Failures.Validation<PlatformSendResult>("No active account matches these emails.");

            notFound = wanted
                .Where(w => found.All(f => !string.Equals(f.Email, w, StringComparison.OrdinalIgnoreCase)))
                .ToList();

            _db.Announcements.Add(announcement);

            var (inApp, mail) = await _delivery.DeliverAsync(announcement, found, ct);
            announcement.AudienceSize = found.Count;
            announcement.InAppCount = inApp;
            announcement.EmailCount = mail;
            announcement.FanOutStatus = FanOutStatus.Done;
        }
        else
        {
            // The background job picks it up within a minute
            _db.Announcements.Add(announcement);
        }

        await _db.SaveChangesAsync(ct);
        return Result<PlatformSendResult>.Success(new PlatformSendResult(ToDto(announcement), notFound));
    }

    public async Task<Result<PagedResult<AnnouncementDto>>> ListAsync(AnnouncementListQuery query, CancellationToken ct)
    {
        var (page, pageSize) = QueryHelpers.NormalizePaging(query.Page, query.PageSize);

        var q = _db.Announcements.AsNoTracking().Where(a => a.OrganizationId == null);
        var total = await q.CountAsync(ct);

        var items = (await q
                .OrderByDescending(a => a.CreatedAt).ThenBy(a => a.Id)
                .Skip((page - 1) * pageSize).Take(pageSize)
                .ToListAsync(ct))
            .Select(ToDto)
            .ToList();

        return Result<PagedResult<AnnouncementDto>>.Success(new PagedResult<AnnouncementDto>(items, page, pageSize, total));
    }

    public async Task<Result<AnnouncementDto>> GetAsync(Guid id, CancellationToken ct)
    {
        var row = await _db.Announcements.AsNoTracking()
            .FirstOrDefaultAsync(a => a.Id == id && a.OrganizationId == null, ct);

        return row is null ? Failures.NotFound<AnnouncementDto>("Announcement") : Result<AnnouncementDto>.Success(ToDto(row));
    }

    public async Task<Result<AnnouncementDto>> StopAsync(Guid id, CancellationToken ct)
    {
        // Messages already delivered stay. Only the rest is not sent.
        await _db.Announcements
            .Where(a => a.Id == id && a.OrganizationId == null && a.FanOutStatus == FanOutStatus.Pending)
            .ExecuteUpdateAsync(s => s.SetProperty(a => a.FanOutStatus, FanOutStatus.Done), ct);

        return await GetAsync(id, ct);
    }

    private static AnnouncementDto ToDto(Announcement a)
        => new(a.Id, a.Title, a.Body, a.Audience, null, null, a.TargetTypes, a.SenderName,
            a.SendInApp, a.SendEmail, a.IsImportant, a.AudienceSize, a.InAppCount, a.EmailCount,
            a.FanOutStatus, a.CreatedAt);
}