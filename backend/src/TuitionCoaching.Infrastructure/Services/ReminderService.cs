using Microsoft.EntityFrameworkCore;
using TuitionCoaching.Application.Common;
using TuitionCoaching.Application.Common.Interfaces;
using TuitionCoaching.Application.Engagement;
using TuitionCoaching.Domain.Entities;
using TuitionCoaching.Infrastructure.Persistence;

namespace TuitionCoaching.Infrastructure.Services;

public class ReminderService : IReminderService
{
    private const int MaxCustomReminders = 20;

    private readonly AppDbContext _db;
    private readonly ICurrentUserService _currentUser;

    public ReminderService(AppDbContext db, ICurrentUserService currentUser)
    {
        _db = db;
        _currentUser = currentUser;
    }

    // ---------- Built-in reminders (Owner / Teacher of the current workspace) ----------

    public async Task<Result<ReminderSettingsDto>> GetSettingsAsync(CancellationToken ct)
    {
        if (_currentUser.UserId is not { } userId || _currentUser.OrganizationId is not { } orgId)
            return Failures.Forbidden<ReminderSettingsDto>();

        return Result<ReminderSettingsDto>.Success(ToDto(await GetOrCreateAsync(userId, orgId, ct)));
    }

    public async Task<Result<ReminderSettingsDto>> UpdateSettingsAsync(
        UpdateReminderSettingsRequest request, CancellationToken ct)
    {
        if (_currentUser.UserId is not { } userId || _currentUser.OrganizationId is not { } orgId)
            return Failures.Forbidden<ReminderSettingsDto>();

        var setting = await GetOrCreateAsync(userId, orgId, ct);

        setting.DayTrackerEnabled = request.DayTrackerEnabled;
        setting.DayTrackerTime = request.DayTrackerTime;
        setting.ReportEnabled = request.ReportEnabled;
        setting.ReportTime = request.ReportTime;
        setting.OnlyScheduledDays = request.OnlyScheduledDays;

        // A new time may still fire today
        setting.LastDayTrackerDate = null;
        setting.LastReportDate = null;

        await _db.SaveChangesAsync(ct);
        return Result<ReminderSettingsDto>.Success(ToDto(setting));
    }

    private async Task<ReminderSetting> GetOrCreateAsync(Guid userId, Guid orgId, CancellationToken ct)
    {
        var setting = await _db.ReminderSettings
            .FirstOrDefaultAsync(s => s.UserId == userId && s.OrganizationId == orgId, ct);

        if (setting is not null) return setting;

        setting = new ReminderSetting { UserId = userId, OrganizationId = orgId };
        _db.ReminderSettings.Add(setting);

        try
        {
            await _db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // A parallel request created it first
            _db.Entry(setting).State = EntityState.Detached;
            setting = await _db.ReminderSettings
                .FirstAsync(s => s.UserId == userId && s.OrganizationId == orgId, ct);
        }

        return setting;
    }

    // ---------- Custom reminders (any logged-in person) ----------

    public async Task<Result<IReadOnlyList<CustomReminderDto>>> ListCustomAsync(CancellationToken ct)
    {
        if (_currentUser.UserId is not { } userId) return Failures.Forbidden<IReadOnlyList<CustomReminderDto>>();

        IReadOnlyList<CustomReminderDto> items = await _db.CustomReminders.AsNoTracking()
            .Where(r => r.UserId == userId)
            .OrderBy(r => r.TimeOfDay).ThenBy(r => r.Id)
            .Select(r => new CustomReminderDto(r.Id, r.Title, r.Message, r.TimeOfDay, r.WeekDays, r.IsActive))
            .ToListAsync(ct);

        return Result<IReadOnlyList<CustomReminderDto>>.Success(items);
    }

    public async Task<Result<CustomReminderDto>> CreateCustomAsync(CustomReminderRequest request, CancellationToken ct)
    {
        if (_currentUser.UserId is not { } userId) return Failures.Forbidden<CustomReminderDto>();

        if (await _db.CustomReminders.CountAsync(r => r.UserId == userId, ct) >= MaxCustomReminders)
            return Failures.Validation<CustomReminderDto>($"You can have at most {MaxCustomReminders} reminders.");

        var reminder = new CustomReminder { UserId = userId, OrganizationId = _currentUser.OrganizationId };
        Apply(reminder, request);

        _db.CustomReminders.Add(reminder);
        await _db.SaveChangesAsync(ct);

        return Result<CustomReminderDto>.Success(ToDto(reminder));
    }

    public async Task<Result<CustomReminderDto>> UpdateCustomAsync(Guid id, CustomReminderRequest request, CancellationToken ct)
    {
        if (_currentUser.UserId is not { } userId) return Failures.Forbidden<CustomReminderDto>();

        var reminder = await _db.CustomReminders.FirstOrDefaultAsync(r => r.Id == id && r.UserId == userId, ct);
        if (reminder is null) return Failures.NotFound<CustomReminderDto>("Reminder");

        Apply(reminder, request);

        // A new time may still fire today
        reminder.LastFiredDate = null;

        await _db.SaveChangesAsync(ct);
        return Result<CustomReminderDto>.Success(ToDto(reminder));
    }

    public async Task<Result<bool>> DeleteCustomAsync(Guid id, CancellationToken ct)
    {
        if (_currentUser.UserId is not { } userId) return Failures.Forbidden<bool>();

        var deleted = await _db.CustomReminders.Where(r => r.Id == id && r.UserId == userId).ExecuteDeleteAsync(ct);
        return deleted == 0 ? Failures.NotFound<bool>("Reminder") : Result<bool>.Success(true);
    }

    private static void Apply(CustomReminder reminder, CustomReminderRequest request)
    {
        reminder.Title = request.Title.Trim();
        reminder.Message = string.IsNullOrWhiteSpace(request.Message) ? null : request.Message.Trim();
        reminder.TimeOfDay = request.TimeOfDay;
        reminder.IsActive = request.IsActive;

        if (string.IsNullOrWhiteSpace(request.WeekDays)) reminder.WeekDays = null;
        else
        {
            DaysHelper.TryNormalize(request.WeekDays, out var days);
            reminder.WeekDays = days;
        }
    }

    private static ReminderSettingsDto ToDto(ReminderSetting s)
        => new(s.DayTrackerEnabled, s.DayTrackerTime, s.ReportEnabled, s.ReportTime, s.OnlyScheduledDays);

    private static CustomReminderDto ToDto(CustomReminder r)
        => new(r.Id, r.Title, r.Message, r.TimeOfDay, r.WeekDays, r.IsActive);
}