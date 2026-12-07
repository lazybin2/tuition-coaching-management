using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TuitionCoaching.Application.Engagement;
using TuitionCoaching.Domain.Enums;
using TuitionCoaching.Infrastructure.Persistence;

namespace TuitionCoaching.Infrastructure.Engagement;

// Runs the scheduler tasks every minute
public class SchedulerWorker : BackgroundService
{
    private readonly IServiceScopeFactory _scopes;
    private readonly SchedulerSettings _settings;
    private readonly ILogger<SchedulerWorker> _logger;

    public SchedulerWorker(
        IServiceScopeFactory scopes, IOptions<SchedulerSettings> settings, ILogger<SchedulerWorker> logger)
    {
        _scopes = scopes;
        _settings = settings.Value;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_settings.Enabled)
        {
            _logger.LogWarning("Scheduler is disabled (Scheduler:Enabled = false).");
            return;
        }

        try { await Task.Delay(TimeSpan.FromSeconds(10), stoppingToken); }
        catch (OperationCanceledException) { return; }

        var interval = TimeSpan.FromSeconds(Math.Max(10, _settings.TickSeconds));

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = _scopes.CreateScope();
                var scheduler = scope.ServiceProvider.GetRequiredService<ISchedulerService>();
                await scheduler.RunAllAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Scheduler error");
            }

            try { await Task.Delay(interval, stoppingToken); }
            catch (OperationCanceledException) { break; }
        }
    }
}

// Sends the phone push of waiting inbox messages
public class PushWorker : BackgroundService
{
    private const int BatchSize = 50;
    private const int MaxAttempts = 5;

    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan LockTime = TimeSpan.FromMinutes(5);

    // Wait before attempt 2, 3, 4, 5
    private static readonly TimeSpan[] Backoff =
    {
        TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(15), TimeSpan.FromMinutes(60)
    };

    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<PushWorker> _logger;

    public PushWorker(IServiceScopeFactory scopes, ILogger<PushWorker> logger)
    {
        _scopes = scopes;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try { await Task.Delay(TimeSpan.FromSeconds(8), stoppingToken); }
        catch (OperationCanceledException) { return; }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (await ProcessAsync(stoppingToken) >= BatchSize) continue;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Push worker error");
            }

            try { await Task.Delay(PollInterval, stoppingToken); }
            catch (OperationCanceledException) { break; }
        }
    }

    private async Task<int> ProcessAsync(CancellationToken ct)
    {
        using var scope = _scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var sender = scope.ServiceProvider.GetRequiredService<IPushSender>();

        var now = DateTime.UtcNow;

        var ids = await db.InboxItems.AsNoTracking()
            .Where(i => (i.Push == PushStatus.Pending && i.PushNextAt <= now)
                        || (i.Push == PushStatus.Sending && i.PushLockedUntil < now))
            .OrderBy(i => i.PushNextAt)
            .Select(i => i.Id)
            .Take(BatchSize)
            .ToListAsync(ct);

        if (ids.Count == 0) return 0;

        // A unique lock time (whole microseconds) marks the rows this worker claimed
        var raw = now.Add(LockTime);
        var lockUntil = new DateTime(raw.Ticks - raw.Ticks % 10, DateTimeKind.Utc)
            .AddTicks(10 * Random.Shared.Next(1, 100_000));

        var claimed = await db.InboxItems
            .Where(i => ids.Contains(i.Id)
                        && ((i.Push == PushStatus.Pending && i.PushNextAt <= now)
                            || (i.Push == PushStatus.Sending && i.PushLockedUntil < now)))
            .ExecuteUpdateAsync(s => s
                .SetProperty(i => i.Push, PushStatus.Sending)
                .SetProperty(i => i.PushLockedUntil, (DateTime?)lockUntil)
                .SetProperty(i => i.PushAttempts, i => i.PushAttempts + 1), ct);

        if (claimed == 0) return 0;

        var items = await db.InboxItems.AsNoTracking()
            .Where(i => i.Push == PushStatus.Sending && i.PushLockedUntil == lockUntil)
            .Select(i => new { i.Id, i.UserId, i.Title, i.Body, i.Type, i.PushAttempts })
            .ToListAsync(ct);

        var userIds = items.Select(i => i.UserId).Distinct().ToList();

        var devices = await db.PushDevices.AsNoTracking()
            .Where(d => userIds.Contains(d.UserId) && d.IsActive)
            .Select(d => new { d.UserId, d.Token })
            .ToListAsync(ct);

        var messages = new List<PushMessage>();
        var owners = new List<(Guid ItemId, string Token)>();

        foreach (var item in items)
        {
            foreach (var device in devices.Where(d => d.UserId == item.UserId))
            {
                messages.Add(new PushMessage(device.Token, item.Title, item.Body, item.Id, item.Type.ToString()));
                owners.Add((item.Id, device.Token));
            }
        }

        var outcomes = messages.Count == 0
            ? Array.Empty<PushOutcome>()
            : (await sender.SendAsync(messages, ct)).ToArray();

        var sentIds = new HashSet<Guid>();
        var errorIds = new HashSet<Guid>();
        var deadTokens = new HashSet<string>();

        for (var i = 0; i < outcomes.Length; i++)
        {
            switch (outcomes[i])
            {
                case PushOutcome.Ok: sentIds.Add(owners[i].ItemId); break;
                case PushOutcome.DeviceNotRegistered: deadTokens.Add(owners[i].Token); break;
                default: errorIds.Add(owners[i].ItemId); break;
            }
        }

        // An item is "sent" when at least one device accepted it
        var sent = sentIds.ToList();
        var retry = items.Where(i => !sentIds.Contains(i.Id) && errorIds.Contains(i.Id) && i.PushAttempts < MaxAttempts).ToList();
        var failed = items.Where(i => !sentIds.Contains(i.Id) && errorIds.Contains(i.Id) && i.PushAttempts >= MaxAttempts)
            .Select(i => i.Id).ToList();
        var noDevice = items.Select(i => i.Id)
            .Where(id => !sentIds.Contains(id) && !errorIds.Contains(id))
            .ToList();

        if (sent.Count > 0) await SetStatusAsync(db, sent, PushStatus.Sent, ct);
        if (failed.Count > 0) await SetStatusAsync(db, failed, PushStatus.Failed, ct);
        if (noDevice.Count > 0) await SetStatusAsync(db, noDevice, PushStatus.NoDevice, ct);

        foreach (var item in retry)
        {
            var wait = Backoff[Math.Min(item.PushAttempts - 1, Backoff.Length - 1)];
            var next = DateTime.UtcNow.Add(wait);

            await db.InboxItems.Where(i => i.Id == item.Id)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(i => i.Push, PushStatus.Pending)
                    .SetProperty(i => i.PushNextAt, next)
                    .SetProperty(i => i.PushLockedUntil, (DateTime?)null), ct);
        }

        // A token that Expo says is gone is switched off, so it is not tried again
        if (deadTokens.Count > 0)
        {
            var dead = deadTokens.ToList();
            await db.PushDevices.Where(d => dead.Contains(d.Token))
                .ExecuteUpdateAsync(s => s.SetProperty(d => d.IsActive, false), ct);
        }

        return items.Count;
    }

    private static Task<int> SetStatusAsync(AppDbContext db, List<Guid> ids, PushStatus status, CancellationToken ct)
        => db.InboxItems.Where(i => ids.Contains(i.Id))
            .ExecuteUpdateAsync(s => s
                .SetProperty(i => i.Push, status)
                .SetProperty(i => i.PushLockedUntil, (DateTime?)null), ct);
}