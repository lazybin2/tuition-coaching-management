using Microsoft.EntityFrameworkCore;
using TuitionCoaching.Application.Announcements;
using TuitionCoaching.Application.Common;
using TuitionCoaching.Application.Common.Interfaces;
using TuitionCoaching.Domain.Entities;
using TuitionCoaching.Domain.Enums;
using TuitionCoaching.Infrastructure.Engagement;
using TuitionCoaching.Infrastructure.Persistence;

namespace TuitionCoaching.Infrastructure.Services;

public class NotificationPreferenceService : INotificationPreferenceService
{
    private static readonly NotificationCategory[] All = Enum.GetValues<NotificationCategory>();

    private readonly AppDbContext _db;
    private readonly ICurrentUserService _currentUser;

    public NotificationPreferenceService(AppDbContext db, ICurrentUserService currentUser)
    {
        _db = db;
        _currentUser = currentUser;
    }

    public async Task<Result<IReadOnlyList<PreferenceDto>>> GetAsync(CancellationToken ct)
    {
        if (_currentUser.UserId is not { } userId) return Failures.Forbidden<IReadOnlyList<PreferenceDto>>();

        return Result<IReadOnlyList<PreferenceDto>>.Success(await BuildAsync(userId, ct));
    }

    public async Task<Result<IReadOnlyList<PreferenceDto>>> UpdateAsync(UpdatePreferencesRequest request, CancellationToken ct)
    {
        if (_currentUser.UserId is not { } userId) return Failures.Forbidden<IReadOnlyList<PreferenceDto>>();

        var rows = await _db.NotificationPreferences.Where(p => p.UserId == userId).ToListAsync(ct);

        foreach (var input in request.Preferences)
        {
            var row = rows.FirstOrDefault(r => r.Category == input.Category);
            var allOn = input.InApp && input.Push && input.Email;

            if (allOn)
            {
                // Everything on is the default, so no row is needed
                if (row is not null) _db.NotificationPreferences.Remove(row);
                continue;
            }

            if (row is null)
            {
                _db.NotificationPreferences.Add(new NotificationPreference
                {
                    UserId = userId,
                    Category = input.Category,
                    InApp = input.InApp,
                    Push = input.Push,
                    Email = input.Email
                });
            }
            else
            {
                row.InApp = input.InApp;
                row.Push = input.Push;
                row.Email = input.Email;
            }
        }

        try
        {
            await _db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            return Failures.Conflict<IReadOnlyList<PreferenceDto>>("Settings were changed by another request. Please try again.");
        }

        _db.ChangeTracker.Clear();
        return Result<IReadOnlyList<PreferenceDto>>.Success(await BuildAsync(userId, ct));
    }

    private async Task<IReadOnlyList<PreferenceDto>> BuildAsync(Guid userId, CancellationToken ct)
    {
        var rows = await _db.NotificationPreferences.AsNoTracking()
            .Where(p => p.UserId == userId)
            .ToListAsync(ct);

        return All
            .Select(c =>
            {
                var row = rows.FirstOrDefault(r => r.Category == c);
                return new PreferenceDto(c, PreferenceCategories.Label(c),
                    row?.InApp ?? true, row?.Push ?? true, row?.Email ?? true);
            })
            .ToList();
    }
}