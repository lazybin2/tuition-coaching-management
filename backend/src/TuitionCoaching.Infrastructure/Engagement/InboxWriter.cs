using Microsoft.EntityFrameworkCore;
using TuitionCoaching.Domain.Entities;
using TuitionCoaching.Domain.Enums;
using TuitionCoaching.Infrastructure.Persistence;

namespace TuitionCoaching.Infrastructure.Engagement;

// One email to send. UserId may be null: the person is then found by the email address
// (only to read their notification preferences).
public record EmailTarget(string To, string Key, Guid? StudentId, Guid? UserId);

// Adds inbox messages and email rows. It never saves: the caller saves, so everything of one
// event is stored together in one transaction.
// Notification preferences are applied here, for every message of every step.
public class InboxWriter
{
    private readonly AppDbContext _db;

    public InboxWriter(AppDbContext db) => _db = db;

    public Task<int> AddAsync(
        IEnumerable<Guid> userIds, InboxType type, string title, string body, string dedupeKey,
        Guid? organizationId, Guid? studentId, Guid? batchId, CancellationToken ct)
        => AddAsync(userIds, type, title, body, dedupeKey, organizationId, studentId, batchId, false, ct);

    // Skips people who already have a message with this key, and people who switched this kind of
    // message off (unless ignorePreferences). Returns how many were added.
    public async Task<int> AddAsync(
        IEnumerable<Guid> userIds, InboxType type, string title, string body, string dedupeKey,
        Guid? organizationId, Guid? studentId, Guid? batchId, bool ignorePreferences, CancellationToken ct)
    {
        var ids = userIds.Distinct().ToList();
        if (ids.Count == 0) return 0;

        var have = (await _db.InboxItems.AsNoTracking()
                .Where(i => i.DedupeKey == dedupeKey && ids.Contains(i.UserId))
                .Select(i => i.UserId)
                .ToListAsync(ct))
            .ToHashSet();

        var prefs = new Dictionary<Guid, NotificationPreference>();

        if (!ignorePreferences && PreferenceCategories.Of(type) is { } category)
        {
            prefs = await _db.NotificationPreferences.AsNoTracking()
                .Where(p => ids.Contains(p.UserId) && p.Category == category)
                .ToDictionaryAsync(p => p.UserId, ct);
        }

        var added = 0;

        foreach (var id in ids.Where(x => !have.Contains(x)))
        {
            prefs.TryGetValue(id, out var pref);

            // Turning in-app off also turns the push off, because the push comes from this message
            if (pref is { InApp: false }) continue;

            _db.InboxItems.Add(new InboxItem
            {
                UserId = id,
                OrganizationId = organizationId,
                Type = type,
                Title = Trim(title, 200),
                Body = Trim(body, 1000),
                DedupeKey = dedupeKey,
                StudentId = studentId,
                BatchId = batchId,
                Push = pref is { Push: false } ? PushStatus.None : PushStatus.Pending
            });
            added++;
        }

        return added;
    }

    // Returns false when the same email was already queued or the person switched it off
    public async Task<bool> QueueEmailAsync(
        Guid organizationId, Guid? studentId, NotificationType type, string to, string subject, string body,
        string dedupeKey, CancellationToken ct)
        => await AddEmailsAsync(
               new[] { new EmailTarget(to, dedupeKey, studentId, null) },
               type, subject, body, organizationId, false, ct) > 0;

    // Many emails with the same text, in a few queries (no query per person)
    public async Task<int> AddEmailsAsync(
        IReadOnlyCollection<EmailTarget> targets, NotificationType type, string subject, string body,
        Guid organizationId, bool ignorePreferences, CancellationToken ct)
    {
        if (targets.Count == 0) return 0;

        var list = targets.GroupBy(t => t.Key).Select(g => g.First()).ToList();
        var keys = list.Select(t => t.Key).ToList();

        var existing = (await _db.Notifications.IgnoreQueryFilters().AsNoTracking()
                .Where(n => keys.Contains(n.DedupeKey))
                .Select(n => n.DedupeKey)
                .ToListAsync(ct))
            .ToHashSet();

        list = list.Where(t => !existing.Contains(t.Key)).ToList();
        if (list.Count == 0) return 0;

        if (!ignorePreferences && PreferenceCategories.Of(type) is { } category)
        {
            var lookup = list.Where(t => t.UserId is null)
                .Select(t => Normalize(t.To))
                .Distinct()
                .ToList();

            var byEmail = lookup.Count == 0
                ? new Dictionary<string, Guid>()
                : (await _db.Users.AsNoTracking()
                        .Where(u => u.NormalizedEmail != null && lookup.Contains(u.NormalizedEmail))
                        .Select(u => new { u.NormalizedEmail, u.Id })
                        .ToListAsync(ct))
                    .ToDictionary(x => x.NormalizedEmail!, x => x.Id);

            Guid? Owner(EmailTarget t)
                => t.UserId ?? (byEmail.TryGetValue(Normalize(t.To), out var id) ? id : null);

            var userIds = list.Select(Owner).Where(id => id != null).Select(id => id!.Value).Distinct().ToList();

            if (userIds.Count > 0)
            {
                var blocked = (await _db.NotificationPreferences.AsNoTracking()
                        .Where(p => userIds.Contains(p.UserId) && p.Category == category && !p.Email)
                        .Select(p => p.UserId)
                        .ToListAsync(ct))
                    .ToHashSet();

                if (blocked.Count > 0)
                    list = list.Where(t => Owner(t) is not { } uid || !blocked.Contains(uid)).ToList();
            }
        }

        foreach (var t in list)
        {
            _db.Notifications.Add(new Notification
            {
                OrganizationId = organizationId,
                StudentId = t.StudentId,
                Type = type,
                ToAddress = Trim(t.To.Trim(), 254),
                Subject = Trim(subject, 300),
                Body = Trim(body, 4000),
                DedupeKey = t.Key
            });
        }

        return list.Count;
    }

    private static string Normalize(string email) => email.Trim().ToUpperInvariant();

    private static string Trim(string value, int max) => value.Length <= max ? value : value[..max];
}