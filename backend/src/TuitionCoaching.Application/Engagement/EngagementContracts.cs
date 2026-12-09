using System.Text.RegularExpressions;
using FluentValidation;
using TuitionCoaching.Application.Common;
using TuitionCoaching.Domain.Enums;

namespace TuitionCoaching.Application.Engagement;

// ---------- Inbox and devices ----------

public record InboxItemDto(
    Guid Id,
    InboxType Type,
    string Title,
    string Body,
    bool IsRead,
    DateTime CreatedAt,
    Guid? StudentId,
    Guid? BatchId,
    PushStatus Push);

public record UnreadCountDto(int Count);

public class InboxQuery
{
    public bool UnreadOnly { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = QueryHelpers.DefaultPageSize;
}

public record RegisterDeviceRequest(string Token, string? Platform, string? DeviceName);

public record DeviceDto(Guid Id, string Platform, string? DeviceName, bool IsActive, DateTime LastSeenAt, string TokenEnd);

// ---------- Reminders ----------

public record ReminderSettingsDto(
    bool DayTrackerEnabled,
    TimeOnly DayTrackerTime,
    bool ReportEnabled,
    TimeOnly ReportTime,
    bool OnlyScheduledDays);

public record UpdateReminderSettingsRequest(
    bool DayTrackerEnabled,
    TimeOnly DayTrackerTime,
    bool ReportEnabled,
    TimeOnly ReportTime,
    bool OnlyScheduledDays);

// WeekDays: "Sat,Mon,Wed" or empty for every day
public record CustomReminderRequest(string Title, string? Message, TimeOnly TimeOfDay, string? WeekDays, bool IsActive = true);

public record CustomReminderDto(Guid Id, string Title, string? Message, TimeOnly TimeOfDay, string? WeekDays, bool IsActive);

// ---------- Report schedule ----------

// StartDate (EveryNDays only): the first sending date. Default: N days from today.
public record ReportScheduleRequest(
    ReportScheduleMode Mode, int? EveryDays, DateOnly? StartDate, bool SendEmail, bool SendInApp);

public record ReportScheduleDto(
    Guid BatchId, ReportScheduleMode Mode, int? EveryDays, DateOnly? NextSendDate, bool SendEmail, bool SendInApp);

// StudentIds empty = the whole batch. Days = how many days the report covers.
public record SendDigestRequest(List<Guid>? StudentIds, int Days = 7);

public record DigestResult(int Sent, int SkippedNoData, int SkippedAlreadySent, int SkippedNoRecipient);

public record SchedulerRunResult(
    int PlansRolled, int CyclesSettled, int DigestsSent, int RemindersSent, int AnnouncementUsers = 0, int HolidaysApplied = 0);

// ---------- Push ----------

public record PushMessage(string To, string Title, string Body, Guid InboxId, string Type);

public enum PushOutcome
{
    Ok = 1,
    DeviceNotRegistered = 2,
    Error = 3
}

public interface IPushSender
{
    // One result per message, in the same order
    Task<IReadOnlyList<PushOutcome>> SendAsync(IReadOnlyList<PushMessage> messages, CancellationToken ct);
}

// ---------- Validators ----------

public class RegisterDeviceRequestValidator : AbstractValidator<RegisterDeviceRequest>
{
    private static readonly Regex TokenPattern =
        new(@"^(Expo|Exponent)PushToken\[[A-Za-z0-9_\-]{8,}\]$", RegexOptions.Compiled);

    public RegisterDeviceRequestValidator()
    {
        RuleFor(x => x.Token).NotEmpty().MaximumLength(200)
            .Must(t => t is not null && TokenPattern.IsMatch(t.Trim()))
            .WithMessage("Token must look like ExponentPushToken[xxxxxxxx].");
        RuleFor(x => x.Platform).MaximumLength(20);
        RuleFor(x => x.DeviceName).MaximumLength(100);
    }
}

public class CustomReminderRequestValidator : AbstractValidator<CustomReminderRequest>
{
    public CustomReminderRequestValidator()
    {
        RuleFor(x => x.Title).NotEmpty().MaximumLength(100);
        RuleFor(x => x.Message).MaximumLength(300);
        RuleFor(x => x.WeekDays)
            .Must(d => DaysHelper.TryNormalize(d, out _))
            .When(x => !string.IsNullOrWhiteSpace(x.WeekDays))
            .WithMessage("Week days must be a comma-separated list of: Sat, Sun, Mon, Tue, Wed, Thu, Fri.");
    }
}

public class ReportScheduleRequestValidator : AbstractValidator<ReportScheduleRequest>
{
    public ReportScheduleRequestValidator()
    {
        RuleFor(x => x.Mode).IsInEnum();

        When(x => x.Mode == ReportScheduleMode.EveryNDays, () =>
        {
            RuleFor(x => x.EveryDays)
                .Must(d => d is >= 1 and <= 60)
                .WithMessage("Every days must be between 1 and 60.");

            RuleFor(x => x.StartDate)
                .Must(d => d is null || (d.Value >= BdTime.Today && d.Value <= BdTime.Today.AddDays(60)))
                .WithMessage("Start date must be between today and 60 days from today.");
        });

        RuleFor(x => x)
            .Must(x => x.Mode == ReportScheduleMode.Manual || x.SendEmail || x.SendInApp)
            .WithMessage("Choose at least one way to send: email or in-app.");
    }
}

public class SendDigestRequestValidator : AbstractValidator<SendDigestRequest>
{
    public SendDigestRequestValidator()
    {
        RuleFor(x => x.Days).InclusiveBetween(1, 31);
        RuleFor(x => x.StudentIds)
            .Must(s => s is null || s.Count <= 500)
            .WithMessage("At most 500 students at once.");
    }
}

// ---------- Services ----------

public interface IInboxService
{
    Task<Result<PagedResult<InboxItemDto>>> ListAsync(InboxQuery query, CancellationToken ct);
    Task<Result<UnreadCountDto>> UnreadCountAsync(CancellationToken ct);
    Task<Result<bool>> MarkReadAsync(Guid id, CancellationToken ct);
    Task<Result<int>> MarkAllReadAsync(CancellationToken ct);

    Task<Result<IReadOnlyList<DeviceDto>>> ListDevicesAsync(CancellationToken ct);
    Task<Result<DeviceDto>> RegisterDeviceAsync(RegisterDeviceRequest request, CancellationToken ct);
    Task<Result<bool>> RemoveDeviceAsync(Guid deviceId, CancellationToken ct);

    // Sends a test message to myself (inbox and push)
    Task<Result<InboxItemDto>> SendTestAsync(CancellationToken ct);
}

public interface IReminderService
{
    Task<Result<ReminderSettingsDto>> GetSettingsAsync(CancellationToken ct);
    Task<Result<ReminderSettingsDto>> UpdateSettingsAsync(UpdateReminderSettingsRequest request, CancellationToken ct);

    Task<Result<IReadOnlyList<CustomReminderDto>>> ListCustomAsync(CancellationToken ct);
    Task<Result<CustomReminderDto>> CreateCustomAsync(CustomReminderRequest request, CancellationToken ct);
    Task<Result<CustomReminderDto>> UpdateCustomAsync(Guid id, CustomReminderRequest request, CancellationToken ct);
    Task<Result<bool>> DeleteCustomAsync(Guid id, CancellationToken ct);
}

public interface IReportDigestService
{
    Task<Result<ReportScheduleDto>> GetScheduleAsync(Guid batchId, CancellationToken ct);
    Task<Result<ReportScheduleDto>> SaveScheduleAsync(Guid batchId, ReportScheduleRequest request, CancellationToken ct);
    Task<Result<DigestResult>> SendAsync(Guid batchId, SendDigestRequest request, CancellationToken ct);
}

public interface ISchedulerService
{
    // Runs every background task once. Safe to call many times.
    Task<SchedulerRunResult> RunAllAsync(CancellationToken ct);
}