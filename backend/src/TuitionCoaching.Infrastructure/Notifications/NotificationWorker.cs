using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using TuitionCoaching.Application.Notifications;
using TuitionCoaching.Domain.Enums;
using TuitionCoaching.Infrastructure.Persistence;

namespace TuitionCoaching.Infrastructure.Notifications;

// Sends queued emails in the background. Several server copies can run together:
// a message is "claimed" with one atomic UPDATE, so it is never sent twice.
public class NotificationWorker : BackgroundService
{
    private const int BatchSize = 20;
    private const int MaxAttempts = 5;

    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan LockTime = TimeSpan.FromMinutes(5);

    // Wait before attempt 2, 3, 4, 5
    private static readonly TimeSpan[] Backoff =
    {
        TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(15), TimeSpan.FromMinutes(60)
    };

    private readonly IServiceScopeFactory _scopes;
    private readonly IEmailSender _email;
    private readonly ILogger<NotificationWorker> _logger;

    public NotificationWorker(IServiceScopeFactory scopes, IEmailSender email, ILogger<NotificationWorker> logger)
    {
        _scopes = scopes;
        _email = email;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_email.IsConfigured)
            _logger.LogWarning("Email is not configured. Messages stay queued until the Email settings are filled.");

        try { await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken); }
        catch (OperationCanceledException) { return; }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var processed = await ProcessAsync(stoppingToken);
                if (processed >= BatchSize) continue; // more may be waiting: go again immediately
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Notification worker error");
            }

            try { await Task.Delay(PollInterval, stoppingToken); }
            catch (OperationCanceledException) { break; }
        }
    }

    private async Task<int> ProcessAsync(CancellationToken ct)
    {
        if (!_email.IsConfigured) return 0;

        using var scope = _scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var now = DateTime.UtcNow;

        // No logged-in user in a worker, so the tenant filter is bypassed on purpose
        var ids = await db.Notifications.IgnoreQueryFilters().AsNoTracking()
            .Where(n => (n.Status == NotificationStatus.Pending && n.NextAttemptAt <= now)
                        || (n.Status == NotificationStatus.Sending && n.LockedUntil < now))
            .OrderBy(n => n.NextAttemptAt)
            .Select(n => n.Id)
            .Take(BatchSize)
            .ToListAsync(ct);

        var processed = 0;

        foreach (var id in ids)
        {
            ct.ThrowIfCancellationRequested();

            var lockUntil = now.Add(LockTime);

            // Atomic claim: only one worker can win this row
            var claimed = await db.Notifications.IgnoreQueryFilters()
                .Where(n => n.Id == id
                    && ((n.Status == NotificationStatus.Pending && n.NextAttemptAt <= now)
                        || (n.Status == NotificationStatus.Sending && n.LockedUntil < now)))
                .ExecuteUpdateAsync(s => s
                    .SetProperty(n => n.Status, NotificationStatus.Sending)
                    .SetProperty(n => n.LockedUntil, (DateTime?)lockUntil)
                    .SetProperty(n => n.Attempts, n => n.Attempts + 1), ct);

            if (claimed == 0) continue;

            var item = await db.Notifications.IgnoreQueryFilters().AsNoTracking()
                .FirstAsync(n => n.Id == id, ct);

            processed++;

            try
            {
                await _email.SendAsync(item.ToAddress, item.Subject, item.Body, ct);

                var sentAt = DateTime.UtcNow;
                await db.Notifications.IgnoreQueryFilters()
                    .Where(n => n.Id == id)
                    .ExecuteUpdateAsync(s => s
                        .SetProperty(n => n.Status, NotificationStatus.Sent)
                        .SetProperty(n => n.SentAt, (DateTime?)sentAt)
                        .SetProperty(n => n.LockedUntil, (DateTime?)null)
                        .SetProperty(n => n.LastError, (string?)null), ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // A malformed address can never succeed, so it is not retried
                var permanent = ex is FormatException || item.Attempts >= MaxAttempts;
                var retryAt = DateTime.UtcNow.Add(Backoff[Math.Min(item.Attempts - 1, Backoff.Length - 1)]);
                var error = ex.Message.Length > 500 ? ex.Message[..500] : ex.Message;
                var status = permanent ? NotificationStatus.Failed : NotificationStatus.Pending;

                _logger.LogWarning("Email {Id} failed (attempt {Attempts}): {Error}", id, item.Attempts, error);

                await db.Notifications.IgnoreQueryFilters()
                    .Where(n => n.Id == id)
                    .ExecuteUpdateAsync(s => s
                        .SetProperty(n => n.Status, status)
                        .SetProperty(n => n.NextAttemptAt, retryAt)
                        .SetProperty(n => n.LockedUntil, (DateTime?)null)
                        .SetProperty(n => n.LastError, (string?)error), CancellationToken.None);
            }
        }

        return processed;
    }
}