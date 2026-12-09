using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TuitionCoaching.Application.Operations;
using TuitionCoaching.Domain.Enums;
using TuitionCoaching.Infrastructure.Persistence;

namespace TuitionCoaching.Infrastructure.Operations;

// Deletes old rows in chunks, so a big table never locks the database for long.
// Safe to run on several servers at once: a row already deleted is simply not found again.
public class CleanupService : ICleanupService
{
    private const int Chunk = 2000;
    private const int MaxChunks = 25;

    private readonly AppDbContext _db;
    private readonly CleanupSettings _settings;
    private readonly ILogger<CleanupService> _logger;

    public CleanupService(AppDbContext db, IOptions<CleanupSettings> settings, ILogger<CleanupService> logger)
    {
        _db = db;
        _settings = settings.Value;
        _logger = logger;
    }

    public async Task<CleanupResult> RunAsync(CancellationToken ct)
    {
        var now = DateTime.UtcNow;

        var tokenCut = now.AddDays(-Math.Max(7, _settings.RefreshTokenDays));
        var notificationCut = now.AddDays(-Math.Max(30, _settings.NotificationDays));
        var inboxCut = now.AddDays(-Math.Max(30, _settings.InboxDays));
        var auditCut = now.AddDays(-Math.Max(90, _settings.AuditDays));
        var paymentCut = now.AddDays(-Math.Max(2, _settings.PendingPaymentDays));
        var deviceCut = now.AddDays(-Math.Max(30, _settings.DeviceDays));

        // Expired or revoked sessions (the refresh lifetime is 30 days, so older rows are useless)
        var tokens = await LoopAsync(async () =>
        {
            var ids = await _db.RefreshTokens.AsNoTracking()
                .Where(t => (t.RevokedAt != null && t.RevokedAt < tokenCut) || t.ExpiresAt < tokenCut)
                .Select(t => t.Id).Take(Chunk).ToListAsync(ct);

            return ids.Count == 0 ? 0 : await _db.RefreshTokens.Where(t => ids.Contains(t.Id)).ExecuteDeleteAsync(ct);
        });

        // Emails that are finished (sent, or given up). Waiting emails are never touched.
        var notifications = await LoopAsync(async () =>
        {
            var ids = await _db.Notifications.IgnoreQueryFilters().AsNoTracking()
                .Where(n => (n.Status == NotificationStatus.Sent || n.Status == NotificationStatus.Failed)
                            && n.CreatedAt < notificationCut)
                .Select(n => n.Id).Take(Chunk).ToListAsync(ct);

            return ids.Count == 0
                ? 0
                : await _db.Notifications.IgnoreQueryFilters().Where(n => ids.Contains(n.Id)).ExecuteDeleteAsync(ct);
        });

        var inbox = await LoopAsync(async () =>
        {
            var ids = await _db.InboxItems.AsNoTracking()
                .Where(i => i.CreatedAt < inboxCut)
                .Select(i => i.Id).Take(Chunk).ToListAsync(ct);

            return ids.Count == 0 ? 0 : await _db.InboxItems.Where(i => ids.Contains(i.Id)).ExecuteDeleteAsync(ct);
        });

        var audit = await LoopAsync(async () =>
        {
            var ids = await _db.AuditLogs.AsNoTracking()
                .Where(a => a.CreatedAt < auditCut)
                .Select(a => a.Id).Take(Chunk).ToListAsync(ct);

            return ids.Count == 0 ? 0 : await _db.AuditLogs.Where(a => ids.Contains(a.Id)).ExecuteDeleteAsync(ct);
        });

        // Online payments nobody finished: closed, not deleted (they are part of the payment history)
        var closed = await _db.PaymentTransactions.IgnoreQueryFilters()
            .Where(t => t.Status == OnlinePaymentStatus.Pending && t.CreatedAt < paymentCut)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.Status, OnlinePaymentStatus.Failed), ct);

        // Phones that stopped working and were not seen for a long time
        var devices = await LoopAsync(async () =>
        {
            var ids = await _db.PushDevices.AsNoTracking()
                .Where(d => !d.IsActive && d.LastSeenAt < deviceCut)
                .Select(d => d.Id).Take(Chunk).ToListAsync(ct);

            return ids.Count == 0 ? 0 : await _db.PushDevices.Where(d => ids.Contains(d.Id)).ExecuteDeleteAsync(ct);
        });

        var result = new CleanupResult(tokens, notifications, inbox, audit, closed, devices);

        _logger.LogInformation(
            "Cleanup done: {Tokens} tokens, {Notifications} emails, {Inbox} inbox, {Audit} audit, {Closed} payments closed, {Devices} devices",
            tokens, notifications, inbox, audit, closed, devices);

        return result;
    }

    // Repeats a delete step until a step deletes less than a full chunk
    private static async Task<int> LoopAsync(Func<Task<int>> step)
    {
        var total = 0;

        for (var i = 0; i < MaxChunks; i++)
        {
            var deleted = await step();
            total += deleted;
            if (deleted < Chunk) break;
        }

        return total;
    }
}