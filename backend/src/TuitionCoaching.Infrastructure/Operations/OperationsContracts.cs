using FluentValidation;
using TuitionCoaching.Application.Common;
using TuitionCoaching.Domain.Enums;

namespace TuitionCoaching.Application.Operations;

// ---------- Export ----------

public record ExportFile(byte[] Content, string FileName, string ContentType);

public interface IExportService
{
    Task<Result<ExportFile>> StudentsExcelAsync(CancellationToken ct);
    Task<Result<ExportFile>> FeesExcelAsync(DateOnly? month, CancellationToken ct);
    Task<Result<ExportFile>> FeesPdfAsync(DateOnly? month, bool onlyDue, CancellationToken ct);
    Task<Result<ExportFile>> PaymentsExcelAsync(DateOnly? month, CancellationToken ct);
}

// ---------- Holidays and cancelled classes ----------

// Holiday: BatchId must be empty. ClassCancelled: BatchId is required.
public record CreateHolidayRequest(DateOnly Date, HolidayKind Kind, Guid? BatchId, string? Reason, bool Notify = true);

public record HolidayDto(
    Guid Id,
    DateOnly Date,
    HolidayKind Kind,
    Guid? BatchId,
    string? BatchName,
    string? Reason,
    bool Applied,
    DateTime CreatedAt);

public class HolidayListQuery
{
    // Default: today to 90 days later
    public DateOnly? From { get; set; }
    public DateOnly? To { get; set; }
    public Guid? BatchId { get; set; }
}

public class CreateHolidayRequestValidator : AbstractValidator<CreateHolidayRequest>
{
    public CreateHolidayRequestValidator()
    {
        RuleFor(x => x.Date).Must(d => d != default).WithMessage("Date is required.");
        RuleFor(x => x.Kind).IsInEnum();
        RuleFor(x => x.Reason).MaximumLength(200);

        RuleFor(x => x.BatchId).NotNull()
            .When(x => x.Kind == HolidayKind.ClassCancelled)
            .WithMessage("Choose the batch whose class is cancelled.");

        RuleFor(x => x.BatchId).Null()
            .When(x => x.Kind == HolidayKind.Holiday)
            .WithMessage("A holiday is for the whole institution. Use ClassCancelled for one batch.");
    }
}

public interface IHolidayService
{
    Task<Result<HolidayDto>> CreateAsync(CreateHolidayRequest request, CancellationToken ct);
    Task<Result<IReadOnlyList<HolidayDto>>> ListAsync(HolidayListQuery query, CancellationToken ct);
    Task<Result<bool>> DeleteAsync(Guid id, CancellationToken ct);
}

// ---------- Cleanup ----------

public record CleanupResult(
    int RefreshTokens,
    int Notifications,
    int InboxItems,
    int AuditLogs,
    int PaymentTransactionsClosed,
    int Devices);

public interface ICleanupService
{
    Task<CleanupResult> RunAsync(CancellationToken ct);
}