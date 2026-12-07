using Microsoft.EntityFrameworkCore;
using TuitionCoaching.Application.Common;
using TuitionCoaching.Application.Common.Interfaces;
using TuitionCoaching.Application.Engagement;
using TuitionCoaching.Domain.Entities;
using TuitionCoaching.Domain.Enums;
using TuitionCoaching.Infrastructure.Persistence;

namespace TuitionCoaching.Infrastructure.Services;

// Every query is limited to the logged-in person's own rows
public class InboxService : IInboxService
{
    private const int MaxDevices = 10;

    private readonly AppDbContext _db;
    private readonly ICurrentUserService _currentUser;

    public InboxService(AppDbContext db, ICurrentUserService currentUser)
    {
        _db = db;
        _currentUser = currentUser;
    }

    public async Task<Result<PagedResult<InboxItemDto>>> ListAsync(InboxQuery query, CancellationToken ct)
    {
        if (_currentUser.UserId is not { } userId) return Failures.Forbidden<PagedResult<InboxItemDto>>();

        var (page, pageSize) = QueryHelpers.NormalizePaging(query.Page, query.PageSize);

        var q = _db.InboxItems.AsNoTracking().Where(i => i.UserId == userId);
        if (query.UnreadOnly) q = q.Where(i => !i.IsRead);

        var total = await q.CountAsync(ct);

        var items = await q
            .OrderByDescending(i => i.CreatedAt).ThenBy(i => i.Id)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(i => new InboxItemDto(
                i.Id, i.Type, i.Title, i.Body, i.IsRead, i.CreatedAt, i.StudentId, i.BatchId, i.Push))
            .ToListAsync(ct);

        return Result<PagedResult<InboxItemDto>>.Success(new PagedResult<InboxItemDto>(items, page, pageSize, total));
    }

    public async Task<Result<UnreadCountDto>> UnreadCountAsync(CancellationToken ct)
    {
        if (_currentUser.UserId is not { } userId) return Failures.Forbidden<UnreadCountDto>();

        var count = await _db.InboxItems.AsNoTracking().CountAsync(i => i.UserId == userId && !i.IsRead, ct);
        return Result<UnreadCountDto>.Success(new UnreadCountDto(count));
    }

    public async Task<Result<bool>> MarkReadAsync(Guid id, CancellationToken ct)
    {
        if (_currentUser.UserId is not { } userId) return Failures.Forbidden<bool>();

        var now = DateTime.UtcNow;

        await _db.InboxItems
            .Where(i => i.Id == id && i.UserId == userId && !i.IsRead)
            .ExecuteUpdateAsync(s => s
                .SetProperty(i => i.IsRead, true)
                .SetProperty(i => i.ReadAt, (DateTime?)now), ct);

        // Someone else's message looks "not found"
        var exists = await _db.InboxItems.AsNoTracking().AnyAsync(i => i.Id == id && i.UserId == userId, ct);
        return exists ? Result<bool>.Success(true) : Failures.NotFound<bool>("Message");
    }

    public async Task<Result<int>> MarkAllReadAsync(CancellationToken ct)
    {
        if (_currentUser.UserId is not { } userId) return Failures.Forbidden<int>();

        var now = DateTime.UtcNow;

        var updated = await _db.InboxItems
            .Where(i => i.UserId == userId && !i.IsRead)
            .ExecuteUpdateAsync(s => s
                .SetProperty(i => i.IsRead, true)
                .SetProperty(i => i.ReadAt, (DateTime?)now), ct);

        return Result<int>.Success(updated);
    }

    // ---------- Devices ----------

    public async Task<Result<IReadOnlyList<DeviceDto>>> ListDevicesAsync(CancellationToken ct)
    {
        if (_currentUser.UserId is not { } userId) return Failures.Forbidden<IReadOnlyList<DeviceDto>>();

        var rows = await _db.PushDevices.AsNoTracking()
            .Where(d => d.UserId == userId)
            .OrderByDescending(d => d.LastSeenAt)
            .Take(20)
            .ToListAsync(ct);

        IReadOnlyList<DeviceDto> items = rows.Select(ToDto).ToList();
        return Result<IReadOnlyList<DeviceDto>>.Success(items);
    }

    public async Task<Result<DeviceDto>> RegisterDeviceAsync(RegisterDeviceRequest request, CancellationToken ct)
    {
        if (_currentUser.UserId is not { } userId) return Failures.Forbidden<DeviceDto>();

        var token = request.Token.Trim();
        var platform = string.IsNullOrWhiteSpace(request.Platform) ? "unknown" : request.Platform.Trim().ToLowerInvariant();
        var name = string.IsNullOrWhiteSpace(request.DeviceName) ? null : request.DeviceName.Trim();

        var device = await _db.PushDevices.FirstOrDefaultAsync(d => d.Token == token, ct);

        if (device is not null)
        {
            // The phone now belongs to this person (for example after a logout and a new login)
            device.UserId = userId;
            device.IsActive = true;
            device.Platform = platform;
            device.DeviceName = name;
            device.LastSeenAt = DateTime.UtcNow;
        }
        else
        {
            device = new PushDevice { UserId = userId, Token = token, Platform = platform, DeviceName = name };
            _db.PushDevices.Add(device);
        }

        try
        {
            await _db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            return Failures.Conflict<DeviceDto>("This device was registered by another request. Please try again.");
        }

        // Keep only the newest devices active
        var extra = await _db.PushDevices.AsNoTracking()
            .Where(d => d.UserId == userId && d.IsActive)
            .OrderByDescending(d => d.LastSeenAt)
            .Skip(MaxDevices)
            .Select(d => d.Id)
            .ToListAsync(ct);

        if (extra.Count > 0)
        {
            await _db.PushDevices.Where(d => extra.Contains(d.Id))
                .ExecuteUpdateAsync(s => s.SetProperty(d => d.IsActive, false), ct);
        }

        return Result<DeviceDto>.Success(ToDto(device));
    }

    public async Task<Result<bool>> RemoveDeviceAsync(Guid deviceId, CancellationToken ct)
    {
        if (_currentUser.UserId is not { } userId) return Failures.Forbidden<bool>();

        var deleted = await _db.PushDevices
            .Where(d => d.Id == deviceId && d.UserId == userId)
            .ExecuteDeleteAsync(ct);

        return deleted == 0 ? Failures.NotFound<bool>("Device") : Result<bool>.Success(true);
    }

    public async Task<Result<InboxItemDto>> SendTestAsync(CancellationToken ct)
    {
        if (_currentUser.UserId is not { } userId) return Failures.Forbidden<InboxItemDto>();

        var item = new InboxItem
        {
            UserId = userId,
            OrganizationId = _currentUser.OrganizationId,
            Type = InboxType.Test,
            Title = "পরীক্ষামূলক বিজ্ঞপ্তি",
            Body = "এটি একটি পরীক্ষামূলক বার্তা। আপনার বিজ্ঞপ্তি ঠিকমতো কাজ করছে।",
            DedupeKey = $"test:{Guid.NewGuid():N}"
        };

        _db.InboxItems.Add(item);
        await _db.SaveChangesAsync(ct);

        return Result<InboxItemDto>.Success(new InboxItemDto(
            item.Id, item.Type, item.Title, item.Body, item.IsRead, item.CreatedAt, null, null, item.Push));
    }

    private static DeviceDto ToDto(PushDevice d)
        => new(d.Id, d.Platform, d.DeviceName, d.IsActive, d.LastSeenAt,
            d.Token.Length >= 6 ? d.Token[^6..] : d.Token);
}