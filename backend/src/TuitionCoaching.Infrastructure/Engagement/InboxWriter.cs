using Microsoft.EntityFrameworkCore;
using TuitionCoaching.Domain.Entities;
using TuitionCoaching.Domain.Enums;
using TuitionCoaching.Infrastructure.Persistence;

namespace TuitionCoaching.Infrastructure.Engagement;

// Adds inbox messages and email rows. It never saves: the caller saves, so everything of one
// event is stored together in one transaction.
public class InboxWriter
{
    private readonly AppDbContext _db;

    public InboxWriter(AppDbContext db) => _db = db;

    // Skips people who already have a message with this key. Returns how many were added.
    public async Task<int> AddAsync(
        IEnumerable<Guid> userIds, InboxType type, string title, string body, string dedupeKey,
        Guid? organizationId, Guid? studentId, Guid? batchId, CancellationToken ct)
    {
        var ids = userIds.Distinct().ToList();
        if (ids.Count == 0) return 0;

        var have = (await _db.InboxItems.AsNoTracking()
                .Where(i => i.DedupeKey == dedupeKey && ids.Contains(i.UserId))
                .Select(i => i.UserId)
                .ToListAsync(ct))
            .ToHashSet();

        var added = 0;

        foreach (var id in ids.Where(x => !have.Contains(x)))
        {
            _db.InboxItems.Add(new InboxItem
            {
                UserId = id,
                OrganizationId = organizationId,
                Type = type,
                Title = Trim(title, 200),
                Body = Trim(body, 1000),
                DedupeKey = dedupeKey,
                StudentId = studentId,
                BatchId = batchId
            });
            added++;
        }

        return added;
    }

    // Returns false when the same email was already queued
    public async Task<bool> QueueEmailAsync(
        Guid organizationId, Guid? studentId, NotificationType type, string to, string subject, string body,
        string dedupeKey, CancellationToken ct)
    {
        if (await _db.Notifications.IgnoreQueryFilters().AsNoTracking().AnyAsync(n => n.DedupeKey == dedupeKey, ct))
            return false;

        _db.Notifications.Add(new Notification
        {
            OrganizationId = organizationId,
            StudentId = studentId,
            Type = type,
            ToAddress = to,
            Subject = Trim(subject, 300),
            Body = Trim(body, 4000),
            DedupeKey = dedupeKey
        });

        return true;
    }

    private static string Trim(string value, int max) => value.Length <= max ? value : value[..max];
}