using Microsoft.EntityFrameworkCore;
using TuitionCoaching.Domain.Enums;
using Microsoft.Extensions.Logging;
namespace TuitionCoaching.Infrastructure.Engagement;

// Delivers big platform announcements (everyone, by account type) in chunks.
// Users are read in order of their id with a cursor, so a million users never load at once.
// Several server copies are safe: a short lock is claimed atomically, and a message key
// (announcement + user) can exist only once, so a repeated chunk adds nothing twice.
public partial class SchedulerService
{
    private const int AnnouncementChunk = 500;
    private const int ChunksPerTick = 6;

    private AnnouncementDelivery Delivery => new(_inbox);

    private async Task<int> FanOutAnnouncementsAsync(CancellationToken ct)
    {
        var now = DateTime.UtcNow;

        var ids = await _db.Announcements.AsNoTracking()
            .Where(a => a.OrganizationId == null && a.FanOutStatus == FanOutStatus.Pending
                        && (a.LockedUntil == null || a.LockedUntil < now))
            .OrderBy(a => a.CreatedAt)
            .Select(a => a.Id)
            .Take(3)
            .ToListAsync(ct);

        var users = 0;

        foreach (var id in ids)
        {
            var lockUntil = now.AddMinutes(5);

            // Atomic claim: only one server copy works on this announcement now
            var claimed = await _db.Announcements
                .Where(a => a.Id == id && a.FanOutStatus == FanOutStatus.Pending
                            && (a.LockedUntil == null || a.LockedUntil < now))
                .ExecuteUpdateAsync(s => s.SetProperty(a => a.LockedUntil, (DateTime?)lockUntil), ct);

            if (claimed == 0) continue;

            try
            {
                for (var i = 0; i < ChunksPerTick; i++)
                {
                    var chunk = await FanOutChunkAsync(id, ct);
                    users += chunk.Count;
                    if (chunk.Finished) break;
                }
            }
            finally
            {
                // Release the lock so the next minute continues
                await _db.Announcements
                    .Where(a => a.Id == id)
                    .ExecuteUpdateAsync(s => s.SetProperty(a => a.LockedUntil, (DateTime?)null), CancellationToken.None);
            }
        }

        return users;
    }

    private async Task<(int Count, bool Finished)> FanOutChunkAsync(Guid id, CancellationToken ct)
    {
        try
        {
            var a = await _db.Announcements
                .FirstOrDefaultAsync(x => x.Id == id && x.FanOutStatus == FanOutStatus.Pending, ct);

            // Stopped by the admin in the meantime
            if (a is null) return (0, true);

            var query = _db.Users.Where(u => u.IsActive);

            if (a.Audience == AnnouncementAudience.AccountTypes)
            {
                var types = (a.TargetTypes ?? string.Empty)
                    .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Select(t => Enum.TryParse<AccountType>(t, out var v) ? (AccountType?)v : null)
                    .Where(v => v != null)
                    .Select(v => v!.Value)
                    .ToList();

                query = query.Where(u => u.AccountType != null && types.Contains(u.AccountType.Value));
            }

            if (a.CursorUserId is { } cursor) query = query.Where(u => u.Id.CompareTo(cursor) > 0);

            var chunk = await query
                .OrderBy(u => u.Id)
                .Select(u => new UserRow(u.Id, u.Email, u.EmailConfirmed))
                .Take(AnnouncementChunk)
                .ToListAsync(ct);

            if (chunk.Count > 0)
            {
                var (inApp, mail) = await Delivery.DeliverAsync(a, chunk, ct);

                a.AudienceSize += chunk.Count;
                a.InAppCount += inApp;
                a.EmailCount += mail;
                a.CursorUserId = chunk[^1].Id;
            }

            var finished = chunk.Count < AnnouncementChunk;
            if (finished) a.FanOutStatus = FanOutStatus.Done;

            // The messages of this chunk and the cursor move together
            await _db.SaveChangesAsync(ct);
            return (chunk.Count, finished);
        }
        catch (DbUpdateException ex)
        {
            _logger.LogWarning(ex, "Could not deliver a chunk of announcement {AnnouncementId}", id);
            return (0, true);
        }
        finally
        {
            _db.ChangeTracker.Clear();
        }
    }
}