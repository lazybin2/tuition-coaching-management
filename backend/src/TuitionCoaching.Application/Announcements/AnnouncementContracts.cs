using FluentValidation;
using TuitionCoaching.Application.Common;
using TuitionCoaching.Domain.Enums;

namespace TuitionCoaching.Application.Announcements;

// ---------- Owner / Teacher ----------

// Audience: Workspace | Batch | Students. BatchId for Batch. StudentIds for Students.
public record SendAnnouncementRequest(
    string Title,
    string Body,
    AnnouncementAudience Audience,
    Guid? BatchId,
    List<Guid>? StudentIds,
    bool SendInApp = true,
    bool SendEmail = false);

// Counts before preferences are applied
public record AnnouncementPreview(int StudentCount, int InAppRecipients, int EmailRecipients, string? BatchName);

// ---------- Platform Admin ----------

// Audience: Everyone (needs ConfirmEveryone) | AccountTypes (AccountTypes) | Users (Emails)
public record PlatformAnnouncementRequest(
    string Title,
    string Body,
    AnnouncementAudience Audience,
    List<AccountType>? AccountTypes,
    List<string>? Emails,
    bool SendInApp = true,
    bool SendEmail = false,
    bool IsImportant = false,
    bool ConfirmEveryone = false);

public record PlatformSendResult(AnnouncementDto Announcement, IReadOnlyList<string> NotFoundEmails);

// ---------- Shared ----------

public record AnnouncementDto(
    Guid Id,
    string Title,
    string Body,
    AnnouncementAudience Audience,
    Guid? BatchId,
    string? BatchName,
    string? TargetTypes,
    string SenderName,
    bool SendInApp,
    bool SendEmail,
    bool IsImportant,
    int AudienceSize,
    int InAppCount,
    int EmailCount,
    FanOutStatus Status,
    DateTime CreatedAt);

public class AnnouncementListQuery
{
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = QueryHelpers.DefaultPageSize;
}

// ---------- Preferences ----------

public record PreferenceDto(NotificationCategory Category, string Label, bool InApp, bool Push, bool Email);

public record PreferenceInput(NotificationCategory Category, bool InApp, bool Push, bool Email);

public record UpdatePreferencesRequest(List<PreferenceInput> Preferences);

// ---------- Validators ----------

public class SendAnnouncementRequestValidator : AbstractValidator<SendAnnouncementRequest>
{
    public SendAnnouncementRequestValidator()
    {
        RuleFor(x => x.Title).NotEmpty().MaximumLength(100);
        RuleFor(x => x.Body).NotEmpty().MaximumLength(1000);

        RuleFor(x => x.Audience)
            .Must(a => a is AnnouncementAudience.Workspace or AnnouncementAudience.Batch or AnnouncementAudience.Students)
            .WithMessage("Audience must be Workspace, Batch or Students.");

        RuleFor(x => x.BatchId).NotNull().When(x => x.Audience == AnnouncementAudience.Batch)
            .WithMessage("Choose a batch.");

        RuleFor(x => x.StudentIds).Cascade(CascadeMode.Stop)
            .NotNull().WithMessage("Choose at least one student.")
            .Must(s => s!.Count is >= 1 and <= 500).WithMessage("Choose between 1 and 500 students.")
            .When(x => x.Audience == AnnouncementAudience.Students);

        RuleFor(x => x)
            .Must(x => x.SendInApp || x.SendEmail)
            .WithMessage("Choose at least one way to send: in-app or email.");
    }
}

public class PlatformAnnouncementRequestValidator : AbstractValidator<PlatformAnnouncementRequest>
{
    public PlatformAnnouncementRequestValidator()
    {
        RuleFor(x => x.Title).NotEmpty().MaximumLength(100);
        RuleFor(x => x.Body).NotEmpty().MaximumLength(1000);

        RuleFor(x => x.Audience)
            .Must(a => a is AnnouncementAudience.Everyone or AnnouncementAudience.AccountTypes or AnnouncementAudience.Users)
            .WithMessage("Audience must be Everyone, AccountTypes or Users.");

        RuleFor(x => x.ConfirmEveryone).Equal(true)
            .When(x => x.Audience == AnnouncementAudience.Everyone)
            .WithMessage("Sending to everyone needs confirmEveryone: true.");

        RuleFor(x => x.AccountTypes).Cascade(CascadeMode.Stop)
            .NotNull().WithMessage("Choose at least one account type.")
            .Must(t => t!.Count is >= 1 and <= 4 && t.All(v => Enum.IsDefined(v)))
            .WithMessage("Choose between 1 and 4 valid account types.")
            .When(x => x.Audience == AnnouncementAudience.AccountTypes);

        RuleFor(x => x.Emails).Cascade(CascadeMode.Stop)
            .NotNull().WithMessage("Give at least one email.")
            .Must(e => e!.Count is >= 1 and <= 200).WithMessage("Give between 1 and 200 emails.")
            .When(x => x.Audience == AnnouncementAudience.Users);

        RuleForEach(x => x.Emails!).NotEmpty().EmailAddress().MaximumLength(254)
            .When(x => x.Audience == AnnouncementAudience.Users && x.Emails is not null);

        RuleFor(x => x)
            .Must(x => x.SendInApp || x.SendEmail)
            .WithMessage("Choose at least one way to send: in-app or email.");
    }
}

public class UpdatePreferencesRequestValidator : AbstractValidator<UpdatePreferencesRequest>
{
    public UpdatePreferencesRequestValidator()
    {
        RuleFor(x => x.Preferences).Cascade(CascadeMode.Stop)
            .NotEmpty()
            .Must(p => p.Count <= 10).WithMessage("Too many items.")
            .Must(p => p.Select(x => x.Category).Distinct().Count() == p.Count)
            .WithMessage("A category cannot appear twice.");

        RuleForEach(x => x.Preferences).ChildRules(p => p.RuleFor(x => x.Category).IsInEnum());
    }
}

// ---------- Services ----------

public interface IAnnouncementService
{
    Task<Result<AnnouncementPreview>> PreviewAsync(SendAnnouncementRequest request, CancellationToken ct);
    Task<Result<AnnouncementDto>> SendAsync(SendAnnouncementRequest request, CancellationToken ct);
    Task<Result<PagedResult<AnnouncementDto>>> ListAsync(AnnouncementListQuery query, CancellationToken ct);
    Task<Result<AnnouncementDto>> GetAsync(Guid id, CancellationToken ct);
}

public interface IPlatformAnnouncementService
{
    Task<Result<PlatformSendResult>> SendAsync(PlatformAnnouncementRequest request, CancellationToken ct);
    Task<Result<PagedResult<AnnouncementDto>>> ListAsync(AnnouncementListQuery query, CancellationToken ct);
    Task<Result<AnnouncementDto>> GetAsync(Guid id, CancellationToken ct);

    // Stops a platform announcement that is still being delivered
    Task<Result<AnnouncementDto>> StopAsync(Guid id, CancellationToken ct);
}

public interface INotificationPreferenceService
{
    Task<Result<IReadOnlyList<PreferenceDto>>> GetAsync(CancellationToken ct);
    Task<Result<IReadOnlyList<PreferenceDto>>> UpdateAsync(UpdatePreferencesRequest request, CancellationToken ct);
}